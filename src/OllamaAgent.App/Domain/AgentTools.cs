using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using static OllamaAgent.App.ExecutableLocator;
using static OllamaAgent.App.ShellArgumentParser;

namespace OllamaAgent.App;

public sealed class AgentTools : IDisposable
{
    private static readonly ToolParameters EmptyParameters = new("object", new Dictionary<string, ToolProperty>(), []);
    private static readonly IReadOnlyDictionary<string, ToolParameters> Schemas = BuildSchemas();

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _webSearchTimeout;
    private readonly ToolPolicy _policy;
    private readonly IToolApproval? _approval;
    private readonly IAppLogger _logger;
    private readonly IReadOnlyDictionary<string, ToolRegistration> _registry;
    private readonly IReadOnlyDictionary<string, PluginTool> _plugins;
    private readonly ToolOutputLimiter _output;
    private readonly IProcessRunner _process;
    private readonly ToolPathPolicy _paths;
    private readonly BuildTools _build;
    private readonly IFileSystemService _filesystem;
    private readonly DocumentationIndex? _docsIndex;

    public AgentTools(HttpClient? http = null, TimeSpan? commandTimeout = null, ToolPolicy? policy = null, IToolApproval? approval = null, TimeSpan? webSearchTimeout = null, IAppLogger? logger = null, IEnumerable<IToolPlugin>? plugins = null, DocumentationIndex? docsIndex = null, IProcessRunner? processRunner = null, IFileSystemService? filesystem = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OllamaAgent/1.0");
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(30);
        _webSearchTimeout = webSearchTimeout ?? TimeSpan.FromSeconds(15);
        _policy = policy ?? new ToolPolicy();
        _approval = approval;
        _logger = logger ?? NullAppLogger.Instance;
        _output = new ToolOutputLimiter(_policy.MaxOutputLength);
        _process = processRunner ?? new ProcessRunner(_policy.WorkingDirectory, _commandTimeout, _output);
        _paths = new ToolPathPolicy(_policy);
        _build = new BuildTools(_process, _policy, _paths);
        _filesystem = filesystem ?? new FileSystemTools(_paths.Resolve, _output);
        _docsIndex = docsIndex;
        _registry = CreateRegistry();
        _plugins = CreatePluginRegistry(plugins);
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _docsIndex?.Dispose();
    }

    public IReadOnlyList<string> Names => _registry.Keys.Concat(_plugins.Keys).ToArray();

    public static string BuildToolPreview(string name, string argument) => ToolApprovalRules.BuildToolPreview(name, argument);

    public bool RequiresApproval(string name) => RequiresApproval(name, "");

    public bool RequiresApproval(string name, string argument)
        => ToolApprovalRules.RequiresApproval(name, argument, _policy.ConfirmationRequiredTools);

    public static string BuildApprovalKey(string toolName, string argument) => ToolApprovalRules.BuildApprovalKey(toolName, argument);

    public static bool AllowsAlwaysApproval(string toolName, string argument) => ToolApprovalRules.AllowsAlwaysApproval(toolName, argument);

    public IReadOnlyList<ToolDefinition> Definitions => GetDefinitions(_policy.EnabledTools);

    public IReadOnlyList<ToolDefinition> GetDefinitions(IEnumerable<string> enabledNames)
        => Names
            .Intersect(enabledNames, StringComparer.OrdinalIgnoreCase)
            .Where(name => _policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Select(BuildDefinition)
            .ToArray();

    /// <summary>Describes a registered tool (built-in or plugin) for the model-facing schema.</summary>
    private ToolDefinition BuildDefinition(string name)
    {
        if (_plugins.TryGetValue(name, out var plugin))
            return new ToolDefinition("function", new ToolFunction(name, plugin.Description, plugin.Parameters));
        return new ToolDefinition("function", new ToolFunction(
            name,
            _registry[name].Description,
            Schemas.TryGetValue(name, out var parameters) ? parameters : EmptyParameters));
    }

    public async Task<ToolResult> ExecuteAsync(string name, string argument, CancellationToken cancellationToken = default)
    {
        _logger.Info($"Tool requested: {name}", "tool");
        try
        {
            if (!_policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                _logger.Warning($"Tool rejected by policy (disabled): {name}", "tool");
                return new(false, $"Tool is disabled: {name}");
            }

            if (name.Equals("web_search", StringComparison.OrdinalIgnoreCase) && !_policy.AllowNetwork)
            {
                _logger.Warning($"Tool rejected by policy (network): {name}", "tool");
                return new(false, "Network access is disabled by tool policy.");
            }

            if (RequiresApproval(name, argument))
            {
                if (_approval is null || !await _approval.ConfirmAsync(name, argument, cancellationToken))
                {
                    _logger.Warning($"Tool rejected by approval: {name}", "tool");
                    return new(false, $"Tool execution requires approval: {name}");
                }
            }

            var handler = ResolveHandler(name);
            if (handler is null)
            {
                _logger.Warning($"Unknown tool requested: {name}", "tool");
                return new(false, $"Unknown tool: {name}");
            }

            var result = await handler(argument, cancellationToken);
            if (result.Success)
                _logger.Info($"Tool succeeded: {name}", "tool");
            else
                _logger.Warning($"Tool failed: {name}", "tool");
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.Warning($"Tool cancelled: {name}", "tool");
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error($"Tool threw exception: {name}", ex, "tool");
            return new(false, ex.Message);
        }
    }

    /// <summary>Built-in tools win over plugins so a plugin cannot shadow a security-sensitive tool.</summary>
    private Func<string, CancellationToken, Task<ToolResult>>? ResolveHandler(string name)
    {
        if (_registry.TryGetValue(name, out var registration)) return registration.Handler;
        return _plugins.TryGetValue(name, out var plugin) ? plugin.Handler : null;
    }

    private IReadOnlyDictionary<string, PluginTool> CreatePluginRegistry(IEnumerable<IToolPlugin>? plugins)
    {
        var registry = new Dictionary<string, PluginTool>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in plugins ?? [])
            foreach (var definition in plugin.Definitions)
            {
                var name = definition.Function.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (_registry.ContainsKey(name))
                {
                    _logger.Warning($"Plugin '{plugin.Name}' tool '{name}' ignored: a built-in tool has the same name.", "tool");
                    continue;
                }

                var toolName = name;
                var owner = plugin;
                registry[name] = new PluginTool(
                    definition.Function.Description,
                    definition.Function.Parameters,
                    (argument, cancellationToken) => owner.ExecuteAsync(toolName, argument, cancellationToken));
            }

        return registry;
    }

    private sealed record PluginTool(string Description, ToolParameters Parameters, Func<string, CancellationToken, Task<ToolResult>> Handler);

    private IReadOnlyDictionary<string, ToolRegistration> CreateRegistry() => new Dictionary<string, ToolRegistration>(StringComparer.OrdinalIgnoreCase)
    {
        ["filesystem"] = new("Read a file or list a directory. Read-only.", _filesystem.ListOrReadAsync),
        ["filesystem_write"] = new("Write a UTF-8 file. Argument JSON: {path, content}. Requires approval.", _filesystem.WriteAsync),
        ["filesystem_mkdir"] = new("Create a directory. Argument JSON: {path}.", _filesystem.MakeDirectoryAsync),
        ["file_read"] = new("Read a UTF-8 text file. Argument JSON: {path}.", _filesystem.ReadAsync),
        ["file_write"] = new("Write a UTF-8 text file. Argument JSON: {path, content}. Requires approval.", _filesystem.WriteAsync),
        ["project_analyzer"] = new("Inspect a project directory without executing commands. Argument JSON: {path} optional.", ProjectAnalyzerAsync),
        ["project_docs_search"] = new("Search project documentation and source text. Argument JSON: {query, path}.", ProjectDocsSearchAsync),
        ["project_test"] = new("Run dotnet test for one project or solution after approval. Argument JSON: {path}.", _build.ProjectTestAsync),
        ["process"] = new("List running processes.", (argument, _) => Task.FromResult(ProcessList())),
        ["command"] = new("Execute one allowed executable directly and return its output. Requires approval. Runtime: " + PlatformCommandGuidance(), _build.RunCommandAsync),
        ["terminal"] = new("Execute an allowed command directly and return its output. Requires approval.", _build.RunCommandAsync),
        ["toolchain"] = new("Discover compilers and build tools available on PATH. Optionally pass a tool name to run its version command.", _build.ToolchainAsync),
        ["build"] = new("Run a compiler or build tool resolved from PATH. Argument JSON: {tool, arguments}. Requires approval.", _build.BuildAsync),
        ["git_status"] = new("Read git working tree status.", (argument, cancellationToken) => RunGitAsync("status", argument, cancellationToken)),
        ["git_diff"] = new("Read git diff.", (argument, cancellationToken) => RunGitAsync("diff", argument, cancellationToken)),
        ["git_log"] = new("Read git commit history.", (argument, cancellationToken) => RunGitAsync("log", argument, cancellationToken)),
        ["git_branch"] = new("Read git branches.", (argument, cancellationToken) => RunGitAsync("branch", argument, cancellationToken)),
        ["git_show"] = new("Read a git object or commit.", (argument, cancellationToken) => RunGitAsync("show", argument, cancellationToken)),
        ["git_add"] = new("Stage files in git. Requires approval.", (argument, cancellationToken) => RunGitAsync("add", argument, cancellationToken)),
        ["git_commit"] = new("Create a git commit. Requires approval.", (argument, cancellationToken) => RunGitAsync("commit", argument, cancellationToken)),
        ["git_push"] = new("Push git commits to a remote. Requires approval.", (argument, cancellationToken) => RunGitAsync("push", argument, cancellationToken)),
        ["git_reset"] = new("Reset git state. Requires approval.", (argument, cancellationToken) => RunGitAsync("reset", argument, cancellationToken)),
        ["git_checkout"] = new("Change git checkout or branch. Requires approval.", (argument, cancellationToken) => RunGitAsync("checkout", argument, cancellationToken)),
        ["git"] = new("Execute an allowed git command directly. Write operations require approval.", RunGitCommandAsync),
        ["github"] = new("Execute an allowed git command directly. Write operations require approval.", RunGitCommandAsync),
        ["web_search"] = new("Search the public web. Argument JSON: {query}.", (argument, cancellationToken) => SearchAsync(GetStructuredArgument(argument, "query"), cancellationToken))
    };

    private static IReadOnlyDictionary<string, ToolParameters> BuildSchemas()
    {
        static ToolParameters ObjectSchema(params (string Name, string Type, string Description, bool Required)[] properties)
            => new("object",
                properties.ToDictionary(property => property.Name, property => new ToolProperty(property.Type, property.Description)),
                properties.Where(property => property.Required).Select(property => property.Name).ToArray());

        var path = ("path", "string", "File or directory path", true);
        var optionalPath = ("path", "string", "Optional project or directory path", false);
        var content = ("content", "string", "UTF-8 file content", true);
        var command = ("command", "string", "Single command line without shell operators", true);
        var optionalArguments = ("arguments", "string", "Additional command arguments", false);
        var requiredArguments = ("arguments", "string", "Git command and arguments", true);
        var query = ("query", "string", "Search query", true);
        return new Dictionary<string, ToolParameters>(StringComparer.OrdinalIgnoreCase)
        {
            ["filesystem"] = ObjectSchema(path),
            ["filesystem_write"] = ObjectSchema(path, content),
            ["filesystem_mkdir"] = ObjectSchema(path),
            ["file_read"] = ObjectSchema(path),
            ["file_write"] = ObjectSchema(path, content),
            ["project_analyzer"] = ObjectSchema(optionalPath),
            ["project_docs_search"] = ObjectSchema(query, optionalPath),
            ["project_test"] = ObjectSchema(path),
            ["process"] = EmptyParameters,
            ["command"] = ObjectSchema(command),
            ["terminal"] = ObjectSchema(command),
            ["toolchain"] = ObjectSchema(("tool", "string", "Optional tool name", false)),
            ["build"] = ObjectSchema(("tool", "string", "Build tool name", true), optionalArguments),
            ["git_status"] = ObjectSchema(optionalArguments),
            ["git_diff"] = ObjectSchema(optionalArguments),
            ["git_log"] = ObjectSchema(optionalArguments),
            ["git_branch"] = ObjectSchema(optionalArguments),
            ["git_show"] = ObjectSchema(optionalArguments),
            ["git_add"] = ObjectSchema(optionalArguments),
            ["git_commit"] = ObjectSchema(optionalArguments),
            ["git_push"] = ObjectSchema(optionalArguments),
            ["git_reset"] = ObjectSchema(optionalArguments),
            ["git_checkout"] = ObjectSchema(optionalArguments),
            ["git"] = ObjectSchema(requiredArguments),
            ["github"] = ObjectSchema(requiredArguments),
            ["web_search"] = ObjectSchema(query)
        };
    }

    private Task<ToolResult> ProjectAnalyzerAsync(string argument, CancellationToken cancellationToken)
    {
        var pathArgument = GetStructuredArgument(argument, "path");
        var path = string.IsNullOrWhiteSpace(pathArgument)
            ? _policy.WorkingDirectory ?? Environment.CurrentDirectory
            : pathArgument;
        var allowed = GetAllowedPath(path);
        if (allowed.Error is not null) return Task.FromResult(new ToolResult(false, allowed.Error));
        if (!Directory.Exists(allowed.FullPath)) return Task.FromResult(new ToolResult(false, $"Project directory not found: {allowed.FullPath}"));
        try
        {
            return Task.FromResult(new ToolResult(true, _output.Limit(ProjectScanner.Analyze(allowed.FullPath, cancellationToken))));
        }
        catch (UnauthorizedAccessException ex) { return Task.FromResult(new ToolResult(false, ex.Message)); }
        catch (IOException ex) { return Task.FromResult(new ToolResult(false, ex.Message)); }
    }

    private async Task<ToolResult> ProjectDocsSearchAsync(string argument, CancellationToken cancellationToken)
    {
        string query;
        string pathArgument;
        try
        {
            using var document = JsonDocument.Parse(argument);
            query = document.RootElement.TryGetProperty("query", out var queryProperty) ? queryProperty.GetString()?.Trim() ?? "" : "";
            pathArgument = document.RootElement.TryGetProperty("path", out var pathProperty) ? pathProperty.GetString()?.Trim() ?? "" : "";
        }
        catch (JsonException) { return new(false, "Documentation search requires JSON with string property 'query' and optional 'path'."); }
        if (query.Length == 0) return new(false, "Documentation search query is required.");
        if (query.Length > 200) return new(false, "Documentation search query is too long.");

        var allowed = GetAllowedPath(string.IsNullOrWhiteSpace(pathArgument) ? _policy.WorkingDirectory ?? Environment.CurrentDirectory : pathArgument);
        if (allowed.Error is not null) return new(false, allowed.Error);
        if (!Directory.Exists(allowed.FullPath)) return new(false, $"Project directory not found: {allowed.FullPath}");

        if (_docsIndex is not null)
        {
            try
            {
                await EnsureIndexUpToDateAsync(allowed.FullPath, cancellationToken);
                var matches = _docsIndex.Search(query, Constants.MaxDocsSearchMatches);
                return matches.Count == 0
                    ? new(true, "No matching documentation found.")
                    : new(true, string.Join(Environment.NewLine, matches.Select(m => $"{Path.GetRelativePath(allowed.FullPath, m.Path)}:{m.LineNumber}: {m.Line}")));
            }
            catch (SqliteException ex)
            {
                _logger.Warning($"Documentation index failed, falling back to linear scan: {ex.Message}", "tool");
            }
        }

        return new(true, await ProjectScanner.SearchDocumentationAsync(allowed.FullPath, query, 500, cancellationToken));
    }

    private async Task EnsureIndexUpToDateAsync(string root, CancellationToken cancellationToken)
    {
        if (_docsIndex is null) return;
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in ProjectScanner.EnumerateProjectEntries(root, cancellationToken).Where(File.Exists).Where(ProjectScanner.IsDocumentationFile))
        {
            cancellationToken.ThrowIfCancellationRequested();
            current.Add(file);
            var info = new FileInfo(file);
            var lastWrite = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            _docsIndex.IndexFile(file, lastWrite);
        }

        // Deleted or renamed files would otherwise stay searchable forever: the index is per project, so
        // anything absent from the current walk is stale by definition.
        foreach (var indexedPath in _docsIndex.IndexedPaths())
        {
            if (!current.Contains(indexedPath)) _docsIndex.RemoveFile(indexedPath);
        }
    }

    private (string FullPath, string? Error) GetAllowedPath(string value) => _paths.Resolve(value);

    private static ToolResult ProcessList() => new(true, string.Join(Environment.NewLine, Process.GetProcesses().OrderBy(x => x.ProcessName).Select(x => $"{x.Id}\t{x.ProcessName}").Take(200)));

    private Task<ToolResult> RunGitAsync(string subcommand, string argument, CancellationToken cancellationToken)
    {
        var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
        if (tokens is null) return Task.FromResult(new ToolResult(false, "Git argument contains an unclosed quote."));
        var validation = GitCommandPolicy.FindForbiddenOption(tokens) ?? GitCommandPolicy.ValidateOutputOptions(tokens, CheckAllowedPath);
        if (validation is not null) return Task.FromResult(new ToolResult(false, validation));
        var git = FindOnPath("git");
        if (git is null) return Task.FromResult(new ToolResult(false, "git executable is not available on PATH."));
        return _process.RunAsync(git, GitCommandPolicy.BuildArguments([subcommand, .. tokens], subcommand), cancellationToken);
    }

    private Task<ToolResult> RunGitCommandAsync(string argument, CancellationToken cancellationToken)
    {
        var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
        if (tokens is null) return Task.FromResult(new ToolResult(false, "Git command contains an unclosed quote."));
        if (tokens.Count == 0) return Task.FromResult(new ToolResult(false, "Git command is required."));

        var operation = GitCommandPolicy.GetOperation(tokens);
        if (operation.Subcommand is null)
            return Task.FromResult(new ToolResult(false, "Git subcommand is required."));
        if (!GitCommandPolicy.IsSubcommandAllowed(operation.Subcommand))
            return Task.FromResult(new ToolResult(false, $"Git subcommand is not allowed: {operation.Subcommand}"));

        var validation = GitCommandPolicy.FindForbiddenOption(tokens)
            ?? GitCommandPolicy.ValidateGlobalOptions(tokens, _policy.UnrestrictedTools, CheckAllowedPath)
            ?? GitCommandPolicy.ValidateOutputOptions(tokens, CheckAllowedPath);
        if (validation is not null) return Task.FromResult(new ToolResult(false, validation));

        var git = FindOnPath("git");
        if (git is null) return Task.FromResult(new ToolResult(false, "git executable is not available on PATH."));
        return _process.RunAsync(git, GitCommandPolicy.BuildArguments(tokens, operation.Subcommand), cancellationToken);
    }

    /// <summary>Path guard handed to <see cref="GitCommandPolicy"/>: the error text, or null when allowed.</summary>
    private string? CheckAllowedPath(string value) => _paths.Check(value);

    private string FormatExternalOutput(string output)
        => "[Untrusted external content]" + Environment.NewLine + _output.Limit(CleanExternalText(output));

    private async Task<ToolResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_webSearchTimeout);
        var baseUrl = _policy.WebSearchUrl ?? "https://api.duckduckgo.com/";
        var json = await _http.GetStringAsync(baseUrl + "?q=" + Uri.EscapeDataString(query) + "&format=json&no_html=1", timeout.Token);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("RelatedTopics", out var relatedTopics))
        {
            var topics = relatedTopics.EnumerateArray().Take(8).Select(x => x.TryGetProperty("Text", out var t) ? t.GetString() : null).OfType<string>();
            var output = string.Join(Environment.NewLine, topics.Select(CleanExternalText));
            if (!string.IsNullOrWhiteSpace(output)) return new(true, FormatExternalOutput(output));
        }

        return root.TryGetProperty("AbstractText", out var abstractText) && abstractText.GetString() is { Length: > 0 } summary
            ? new(true, FormatExternalOutput(summary))
            : new(false, "No search results found.");
    }

    /// <summary>External text is untrusted: markup is reduced to text instead of being shown as-is.</summary>
    private static string CleanExternalText(string value) => HtmlSanitizer.ExtractPlainText(value);
}
