using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using static OllamaAgent.App.ExecutableLocator;
using static OllamaAgent.App.ShellArgumentParser;

namespace OllamaAgent.App;

public sealed partial class AgentTools : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _webSearchTimeout;
    private readonly ToolPolicy _policy;
    private readonly IToolApproval? _approval;
    private readonly IAppLogger _logger;
    private readonly IReadOnlyDictionary<string, ToolRegistration> _registry;
    private readonly PluginToolRegistry _plugins;
    private readonly ToolOutputLimiter _output;
    private readonly IProcessRunner _process;
    private readonly ToolPathPolicy _paths;
    private readonly BuildTools _build;
    private readonly IFileSystemService _filesystem;
    private readonly DocumentationIndex? _docsIndex;
    private readonly SkillToolRestriction? _skillRestriction;

    public AgentTools(HttpClient? http = null, TimeSpan? commandTimeout = null, ToolPolicy? policy = null, IToolApproval? approval = null, TimeSpan? webSearchTimeout = null, IAppLogger? logger = null, IEnumerable<IToolPlugin>? plugins = null, DocumentationIndex? docsIndex = null, IProcessRunner? processRunner = null, IFileSystemService? filesystem = null, SkillToolRestriction? skillRestriction = null)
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
        _skillRestriction = skillRestriction;
        _registry = CreateRegistry();
        _plugins = new PluginToolRegistry(_logger);
        _plugins.Changed += (_, _) => ToolsChanged?.Invoke(this, EventArgs.Empty);
        _plugins.Add(plugins ?? [], IsBuiltIn);
    }

    /// <summary>
    /// Clears the tool limit a skill may have set, so the next run starts from the full list again.
    /// </summary>
    public void ResetSkillRestriction() => _skillRestriction?.Reset();

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _docsIndex?.Dispose();
    }

    public IReadOnlyList<string> Names => _registry.Keys.Concat(_plugins.Names).ToArray();

    /// <summary>
    /// Raised after the set of plugin-contributed tools changes. A view listens to this so a server that
    /// reconnected or dropped does not need the whole runtime to be rebuilt before its tools are visible.
    /// </summary>
    public event EventHandler? ToolsChanged;

    /// <summary>
    /// Registers the tools of <paramref name="plugins"/> and returns the tool names that were added.
    /// </summary>
    /// <remarks>
    /// A plugin whose <see cref="IToolPlugin.Name"/> is already registered replaces its own tools, so a
    /// reconnect can refresh a server's tool list without leaving stale entries behind. Built-in tools and
    /// tools of a different plugin keep their names: the first owner wins and the collision is logged.
    /// </remarks>
    public IReadOnlyList<string> AddPlugins(IEnumerable<IToolPlugin> plugins)
        => _plugins.Add(plugins, IsBuiltIn);

    /// <summary>Removes every tool contributed by the plugin named <paramref name="pluginName"/>.</summary>
    /// <returns><c>true</c> when at least one tool was removed.</returns>
    public bool RemovePlugin(string pluginName) => _plugins.Remove(pluginName);

    public static string BuildToolPreview(string name, string argument) => ToolApprovalRules.BuildToolPreview(name, argument);

    public bool RequiresApproval(string name) => RequiresApproval(name, "");

    public bool RequiresApproval(string name, string argument)
        => ToolApprovalRules.RequiresApproval(name, argument, _policy.ConfirmationRequiredTools, _policy.RequireApprovalForMcp);

    public static string BuildApprovalKey(string toolName, string argument) => ToolApprovalRules.BuildApprovalKey(toolName, argument);

    public static bool AllowsAlwaysApproval(string toolName, string argument) => ToolApprovalRules.AllowsAlwaysApproval(toolName, argument);

    public IReadOnlyList<ToolDefinition> Definitions => GetDefinitions(_policy.EnabledTools);

    public IReadOnlyList<ToolDefinition> GetDefinitions(IEnumerable<string> enabledNames)
    {
        var enabled = enabledNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var builtIn = _registry.Keys
            .Where(name => enabled.Contains(name) && IsAllowedByPolicy(name))
            .Select(BuildBuiltInDefinition)
            .ToArray();
        // Built-in tools first, then plugins in registration order: the cut is predictable, so a server
        // added later cannot push a built-in tool out of the request.
        var definitions = new List<ToolDefinition>(builtIn);
        definitions.AddRange(_plugins.Definitions(enabledNames, IsAllowedByPolicy));
        return definitions.Take(Constants.MaxToolsPerRequest).ToArray();
    }

    /// <summary>Whether a built-in tool name is already taken, so a plugin cannot shadow it.</summary>
    private bool IsBuiltIn(string name) => _registry.ContainsKey(name);

    /// <summary>
    /// Whether the policy permits a tool at all. An MCP tool cannot be listed in
    /// <see cref="ToolPolicy.EnabledTools"/>: its name only exists once a server answers, so what gates it is
    /// the server configuration plus <see cref="ToolPolicy.RequireApprovalForMcp"/>. The per-run selection
    /// handed to <see cref="GetDefinitions"/> still decides which of them the model sees.
    /// </summary>
    private bool IsAllowedByPolicy(string name)
        => _skillRestriction?.Allows(name) is not false
            && (McpToolNaming.IsExternalTool(name) || _policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Whether an active skill blocks this tool, so the message can say so.</summary>
    private bool BlockedBySkill(string name) => _skillRestriction is { IsActive: true } && !_skillRestriction.Allows(name);

    /// <summary>Describes a built-in tool for the model-facing schema.</summary>
    private ToolDefinition BuildBuiltInDefinition(string name)
        => new("function", new ToolFunction(
            name,
            _registry[name].Description,
            Schemas.TryGetValue(name, out var parameters) ? parameters : EmptyParameters));

    public async Task<ToolResult> ExecuteAsync(string name, string argument, CancellationToken cancellationToken = default)
    {
        _logger.Info($"Tool requested: {name}", "tool");
        try
        {
            if (!IsAllowedByPolicy(name))
            {
                if (BlockedBySkill(name))
                {
                    _logger.Warning($"Tool rejected by the active skill's allowed-tools: {name}", "tool");
                    return new(false, $"Tool is not allowed by the active skill: {name}");
                }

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
        return _plugins.TryGet(name, out var plugin) ? plugin.Handler : null;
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
