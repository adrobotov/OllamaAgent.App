using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace OllamaAgent.App;

public sealed class AgentTools : IDisposable
{
    private static readonly StringComparison PathComparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static readonly HashSet<string> GitAlwaysWrite = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "am", "apply", "checkout", "cherry-pick", "clean", "clone", "commit", "fetch",
        "gc", "init", "merge", "mv", "prune", "pull", "push", "rebase", "reset", "restore",
        "revert", "rm", "stash", "switch"
    };

    private static readonly HashSet<string> GitGlobalOptionsWithValue = new(StringComparer.OrdinalIgnoreCase)
    {
        "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--exec-path", "--config-env",
        "--super-prefix", "--upload-pack", "--receive-pack"
    };

    private static readonly HashSet<string> GitForbiddenGlobalOptions = new(StringComparer.Ordinal)
    {
        "-c", "--config-env", "--exec-path", "--upload-pack", "--receive-pack"
    };

    private static readonly HashSet<string> BranchWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-d", "-D", "-m", "-M", "-c", "-C", "--delete", "--move", "--copy", "--edit-description",
        "--set-upstream-to", "--unset-upstream"
    };

    private static readonly HashSet<string> BranchReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-a", "-r", "-v", "-vv", "--list", "--show-current", "--contains", "--merged", "--no-merged",
        "--points-at", "--format", "--sort", "--column", "--omit-empty"
    };

    private static readonly HashSet<string> TagWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-d", "--delete", "-a", "--annotate", "-s", "--sign", "-m", "-f", "--force", "-u",
        "--local-user", "-F", "--file", "--cleanup", "-e", "--edit"
    };

    private static readonly HashSet<string> TagReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-l", "--list", "-n", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at",
        "--sort", "--format", "--column"
    };

    private static readonly HashSet<string> RemoteWriteSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "remove", "rm", "rename", "set-url", "set-head", "prune", "update"
    };

    private static readonly HashSet<string> ConfigReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--get", "--get-all", "--get-regexp", "--list", "-l", "--show-origin", "--show-scope", "--name-only"
    };

    private static readonly HashSet<string> ConfigWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--unset", "--unset-all", "--add", "--replace-all", "--rename-section", "--remove-section", "-e", "--edit"
    };

    private static readonly HashSet<string> GitAllowedSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "diff", "log", "show", "branch", "tag", "remote", "config", "add", "commit", "push",
        "reset", "checkout", "restore", "switch", "merge", "rebase", "cherry-pick", "revert", "rm", "mv",
        "clone", "fetch", "pull", "init", "apply", "am", "clean", "stash", "worktree", "submodule",
        "reflog", "rev-parse", "ls-files", "blame", "describe", "shortlog", "show-ref", "for-each-ref",
        "cat-file", "grep", "gc", "prune"
    };

    private static readonly HashSet<string> GitForbiddenOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--config-env", "--exec-path", "--upload-pack", "--receive-pack", "--exec", "--ext-diff",
        "--textconv", "--open-files-in-pager", "--pager", "--editor", "--template", "--separate-git-dir", "--config"
    };

    private static readonly string[] GitForbiddenOptionPrefixes =
    [
        "--config-env=", "--exec-path=", "--upload-pack=", "--receive-pack=", "--exec=",
        "--open-files-in-pager=", "--pager=", "--editor=", "--template=", "--separate-git-dir=", "--config="
    ];

    private static readonly HashSet<string> GitDiffLikeSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "diff", "show", "log", "format-patch"
    };

    private static readonly string[] KnownBuildTools =
    [
        "dotnet", "msbuild", "cl", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm",
        "python", "python3", "cmake", "make"
    ];

    private static readonly Lazy<string> EmptyHooksDirectory = new(() =>
    {
        var path = Path.Combine(AppPaths.ApplicationDirectory, "git-hooks-empty");
        Directory.CreateDirectory(path);
        return path;
    });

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

    public AgentTools(HttpClient? http = null, TimeSpan? commandTimeout = null, ToolPolicy? policy = null, IToolApproval? approval = null, TimeSpan? webSearchTimeout = null, IAppLogger? logger = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OllamaAgent/1.0");
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(30);
        _webSearchTimeout = webSearchTimeout ?? TimeSpan.FromSeconds(15);
        _policy = policy ?? new ToolPolicy();
        _approval = approval;
        _logger = logger ?? NullAppLogger.Instance;
        _registry = CreateRegistry();
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }

    public IReadOnlyList<string> Names => _registry.Keys.ToArray();

    public static string BuildToolPreview(string name, string argument)
    {
        var display = name.ToLowerInvariant() switch
        {
            "command" or "terminal" => GetStructuredArgument(argument, "command"),
            "web_search" => GetStructuredArgument(argument, "query"),
            _ when name.StartsWith("git_", StringComparison.OrdinalIgnoreCase)
                || name.Equals("git", StringComparison.OrdinalIgnoreCase)
                || name.Equals("github", StringComparison.OrdinalIgnoreCase) => GetStructuredArgument(argument, "arguments"),
            _ => argument
        };
        var trimmed = display.Trim();
        var gitCommand = name.ToLowerInvariant() switch
        {
            "git_status" => "git status",
            "git_diff" => "git diff",
            "git_log" => "git log",
            "git_branch" => "git branch",
            "git_show" => "git show",
            "git_add" => "git add",
            "git_commit" => "git commit",
            "git_push" => "git push",
            "git_reset" => "git reset",
            "git_checkout" => "git checkout",
            "git" or "github" => "git",
            "project_test" => "dotnet test",
            _ => null
        };
        return gitCommand is null
            ? $"Tool: {name}{Environment.NewLine}Argument: {trimmed}"
            : $"Command: {gitCommand}{(trimmed.Length == 0 ? "" : " " + trimmed)}";
    }

    public bool RequiresApproval(string name) => RequiresApproval(name, "");

    public bool RequiresApproval(string name, string argument)
    {
        if (_policy.ConfirmationRequiredTools.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;

        if (name.Equals("git", StringComparison.OrdinalIgnoreCase) || name.Equals("github", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            var operation = GetGitOperation(tokens);
            return operation.Subcommand is not null && IsGitWriteOperation(operation.Subcommand, operation.Arguments);
        }

        if (name.StartsWith("git_", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            if (ContainsOutputOption(tokens)) return true;
            if (name.Equals("git_branch", StringComparison.OrdinalIgnoreCase)) return IsBranchWrite(tokens);
            return false;
        }

        return false;
    }

    public static string BuildApprovalKey(string toolName, string argument)
    {
        var name = toolName.Trim().ToLowerInvariant();
        if (name is "git" or "github")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            var subcommand = tokens is null ? null : GetGitOperation(tokens).Subcommand;
            return subcommand is null ? "git" : "git " + subcommand.ToLowerInvariant();
        }

        if (name.StartsWith("git_", StringComparison.Ordinal)) return name;

        if (name is "command" or "terminal")
        {
            var command = GetStructuredArgument(argument, "command");
            return name + " " + NormalizeKey(command);
        }

        if (name is "build")
            return "build " + (TryGetJsonProperty(argument, "tool")?.ToLowerInvariant() ?? "");

        if (name is "file_write" or "filesystem_write" or "file_read" or "filesystem" or "project_test")
        {
            var path = TryGetJsonProperty(argument, "path") ?? GetStructuredArgument(argument, "path");
            return name + " " + NormalizeKey(path);
        }

        return name + " " + NormalizeKey(argument);
    }

    public static bool AllowsAlwaysApproval(string toolName, string argument)
    {
        var name = toolName.Trim().ToLowerInvariant();
        if (name is "command" or "terminal" or "build" or "project_test") return false;

        if (name is "git" or "github")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            var operation = GetGitOperation(tokens);
            return operation.Subcommand is not null && !IsGitWriteOperation(operation.Subcommand, operation.Arguments);
        }

        if (name is "git_add" or "git_commit" or "git_push" or "git_reset" or "git_checkout") return false;

        if (name.StartsWith("git_", StringComparison.Ordinal))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is not null && ContainsOutputOption(tokens)) return false;
        }

        if (name == "git_branch")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            return tokens is null || !IsBranchWrite(tokens);
        }

        return true;
    }

    public IReadOnlyList<ToolDefinition> Definitions => GetDefinitions(_policy.EnabledTools);

    public IReadOnlyList<ToolDefinition> GetDefinitions(IEnumerable<string> enabledNames)
        => _registry.Keys
            .Intersect(enabledNames, StringComparer.OrdinalIgnoreCase)
            .Where(name => _policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Select(name => new ToolDefinition("function", new ToolFunction(
                name,
                _registry[name].Description,
                Schemas.TryGetValue(name, out var parameters) ? parameters : EmptyParameters)))
            .ToArray();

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

            if (!_registry.TryGetValue(name, out var registration))
            {
                _logger.Warning($"Unknown tool requested: {name}", "tool");
                return new(false, $"Unknown tool: {name}");
            }

            var result = await registration.Handler(argument, cancellationToken);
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

    private IReadOnlyDictionary<string, ToolRegistration> CreateRegistry() => new Dictionary<string, ToolRegistration>(StringComparer.OrdinalIgnoreCase)
    {
        ["filesystem"] = new("Read a file or list a directory. Read-only.", FileSystemAsync),
        ["filesystem_write"] = new("Write a UTF-8 file. Argument JSON: {path, content}. Requires approval.", FileSystemWriteAsync),
        ["filesystem_mkdir"] = new("Create a directory. Argument JSON: {path}.", FileSystemMakeDirectoryAsync),
        ["file_read"] = new("Read a UTF-8 text file. Argument JSON: {path}.", FileReadAsync),
        ["file_write"] = new("Write a UTF-8 text file. Argument JSON: {path, content}. Requires approval.", FileSystemWriteAsync),
        ["project_analyzer"] = new("Inspect a project directory without executing commands. Argument JSON: {path} optional.", ProjectAnalyzerAsync),
        ["project_docs_search"] = new("Search project documentation and source text. Argument JSON: {query, path}.", ProjectDocsSearchAsync),
        ["project_test"] = new("Run dotnet test for one project or solution after approval. Argument JSON: {path}.", ProjectTestAsync),
        ["process"] = new("List running processes.", (argument, _) => Task.FromResult(ProcessList())),
        ["command"] = new("Execute one allowed executable directly and return its output. Requires approval. Runtime: " + PlatformCommandGuidance(), RunCommandAsync),
        ["terminal"] = new("Execute an allowed command directly and return its output. Requires approval.", RunCommandAsync),
        ["toolchain"] = new("Discover compilers and build tools available on PATH. Optionally pass a tool name to run its version command.", ToolchainAsync),
        ["build"] = new("Run a compiler or build tool resolved from PATH. Argument JSON: {tool, arguments}. Requires approval.", BuildAsync),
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

    private static (string? Subcommand, IReadOnlyList<string> Arguments) GetGitOperation(IReadOnlyList<string> tokens)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--")
                return index + 1 < tokens.Count ? (tokens[index + 1], tokens.Skip(index + 2).ToArray()) : (null, []);

            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                if (GitGlobalOptionsWithValue.Contains(token) && index + 1 < tokens.Count) index++;
                continue;
            }

            if (token.StartsWith("-", StringComparison.Ordinal))
            {
                if (GitGlobalOptionsWithValue.Contains(token) && index + 1 < tokens.Count) index++;
                continue;
            }

            return (token, tokens.Skip(index + 1).ToArray());
        }

        return (null, []);
    }

    private static bool IsGitWriteOperation(string subcommand, IReadOnlyList<string> arguments)
    {
        if (GitAlwaysWrite.Contains(subcommand)) return true;

        return subcommand.ToLowerInvariant() switch
        {
            "branch" => IsBranchWrite(arguments),
            "tag" => IsTagWrite(arguments),
            "remote" => IsRemoteWrite(arguments),
            "config" => IsConfigWrite(arguments),
            "stash" => !FirstArgumentIn(arguments, "list", "show"),
            "worktree" => !FirstArgumentIn(arguments, "list"),
            "submodule" => !FirstArgumentIn(arguments, "status", "summary"),
            "reflog" => FirstArgumentIn(arguments, "expire", "delete"),
            _ => false
        };
    }

    private static bool IsBranchWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Any(argument => BranchWriteFlags.Contains(argument))) return true;
        return arguments.Any(argument => !argument.StartsWith("-", StringComparison.Ordinal))
            && !arguments.Any(argument => BranchReadFlags.Contains(argument));
    }

    private static bool IsTagWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0) return false;
        if (arguments.Any(argument => TagWriteFlags.Contains(argument))) return true;
        return arguments.Any(argument => !argument.StartsWith("-", StringComparison.Ordinal))
            && !arguments.Any(argument => TagReadFlags.Contains(argument));
    }

    private static bool IsRemoteWrite(IReadOnlyList<string> arguments)
        => arguments.Count > 0 && RemoteWriteSubcommands.Contains(arguments[0]);

    private static bool IsConfigWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Any(argument => ConfigWriteFlags.Contains(argument))) return true;
        if (arguments.Any(argument => ConfigReadFlags.Contains(argument))) return false;
        var values = arguments.Where(argument => !argument.StartsWith("-", StringComparison.Ordinal)).ToArray();
        return values.Length >= 2;
    }

    private static bool FirstArgumentIn(IReadOnlyList<string> arguments, params string[] values)
        => arguments.Count > 0 && values.Contains(arguments[0], StringComparer.OrdinalIgnoreCase);

    private static bool ContainsOutputOption(IReadOnlyList<string> arguments)
        => arguments.Any(argument => argument.StartsWith("--output", StringComparison.OrdinalIgnoreCase));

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
            var lines = new List<string> { $"Project: {allowed.FullPath}" };
            var entries = EnumerateProjectEntries(allowed.FullPath, cancellationToken).Take(200).ToArray();
            lines.Add($"Entries: {entries.Length}");
            lines.AddRange(entries.Select(entry => $"- {Path.GetRelativePath(allowed.FullPath, entry)}"));
            var projectFiles = entries.Where(File.Exists)
                .Where(file => Path.GetExtension(file).Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(file).Equals(".slnx", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(file).Equals(".sln", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            lines.Add("Project files:");
            lines.AddRange(projectFiles.Select(file => $"- {Path.GetRelativePath(allowed.FullPath, file)}"));
            foreach (var projectFile in projectFiles.Where(file => Path.GetExtension(file).Equals(".csproj", StringComparison.OrdinalIgnoreCase)))
                lines.AddRange(ReadProjectMetadata(projectFile, allowed.FullPath));
            return Task.FromResult(new ToolResult(true, LimitOutput(string.Join(Environment.NewLine, lines))));
        }
        catch (UnauthorizedAccessException ex) { return Task.FromResult(new ToolResult(false, ex.Message)); }
        catch (IOException ex) { return Task.FromResult(new ToolResult(false, ex.Message)); }
    }

    private static IReadOnlyList<string> ReadProjectMetadata(string projectFile, string root)
    {
        var lines = new List<string>();
        try
        {
            using var stream = File.OpenRead(projectFile);
            var document = XDocument.Load(stream, LoadOptions.None);
            var properties = document.Descendants().Where(node => node.Parent?.Name.LocalName == "PropertyGroup")
                .ToDictionary(node => node.Name.LocalName, node => node.Value.Trim(), StringComparer.OrdinalIgnoreCase);
            var frameworks = properties.TryGetValue("TargetFrameworks", out var multiple) ? multiple : properties.GetValueOrDefault("TargetFramework", "unknown");
            var isTest = properties.TryGetValue("IsTestProject", out var testValue) && testValue.Equals("true", StringComparison.OrdinalIgnoreCase)
                || document.Descendants().Any(node => node.Name.LocalName == "PackageReference" && (node.Attribute("Include")?.Value.Contains("test", StringComparison.OrdinalIgnoreCase) == true));
            lines.Add($"Project metadata: {Path.GetRelativePath(root, projectFile)} | TargetFramework={frameworks} | TestProject={isTest}");
            foreach (var reference in document.Descendants().Where(node => node.Name.LocalName == "ProjectReference").Select(node => node.Attribute("Include")?.Value).Where(value => !string.IsNullOrWhiteSpace(value)))
                lines.Add($"  ProjectReference: {reference}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            lines.Add($"Project metadata unavailable: {Path.GetRelativePath(root, projectFile)} | {ex.Message}");
        }
        return lines;
    }

    private static IEnumerable<string> EnumerateProjectEntries(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(directory).ToArray(); }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }
            foreach (var entry in entries.Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                // Reparse points can resolve outside the allowed project root.
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) continue;

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    var name = Path.GetFileName(entry);
                    if (name is ".git" or "bin" or "obj" or "node_modules") continue;
                    yield return entry;
                    pending.Push(entry);
                }
                else yield return entry;
            }
        }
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
        var results = new List<string>();
        foreach (var file in EnumerateProjectEntries(allowed.FullPath, cancellationToken).Where(File.Exists).Take(500))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDocumentationFile(file)) continue;
            try
            {
                var lineNumber = 0;
                await foreach (var line in File.ReadLinesAsync(file, cancellationToken))
                {
                    lineNumber++;
                    if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add($"{Path.GetRelativePath(allowed.FullPath, file)}:{lineNumber}: {line.Trim()}");
                        if (results.Count >= 50) return new(true, string.Join(Environment.NewLine, results));
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new(true, results.Count == 0 ? "No matching documentation found." : string.Join(Environment.NewLine, results));
    }

    private static bool IsDocumentationFile(string path)
        => new[] { ".md", ".markdown", ".txt", ".rst", ".cs", ".csproj", ".sln", ".slnx", ".json", ".yaml", ".yml", ".xml", ".config" }
            .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private async Task<ToolResult> ProjectTestAsync(string argument, CancellationToken cancellationToken)
    {
        if (!TryGetJsonStringProperties(argument, out var pathArgument, "path"))
            return new(false, "Project test requires JSON with string property 'path'.");
        var path = GetAllowedPath(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        var extension = Path.GetExtension(path.FullPath);
        if (!extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".sln", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
            return new(false, "Project test path must be a .csproj, .sln, or .slnx file.");
        if (!File.Exists(path.FullPath)) return new(false, $"Project or solution file not found: {path.FullPath}");
        var dotnet = FindOnPath(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet")
            ?? FindOnPath("dotnet");
        return dotnet is null
            ? new(false, "dotnet executable is not available on PATH.")
            : await RunExecutableAsync(dotnet, ["test", path.FullPath, "--no-restore"], cancellationToken);
    }

    private static string PlatformCommandGuidance()
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "Windows. Commands run directly without a shell; shell operators (&, ;, |, $, <, >) and newlines are rejected. Use one command per tool call; use filesystem tools for files and directories. Compilers and build tools are available through the toolchain and build tools."
            : $"{RuntimeInformation.OSDescription}. Commands run directly without a shell; shell operators (&, ;, |, $, <, >) and newlines are rejected. Use one command per tool call; use filesystem tools for files and directories. Use the toolchain and build tools for compiler invocations.";

    private async Task<ToolResult> ToolchainAsync(string argument, CancellationToken cancellationToken)
    {
        var requested = string.Empty;
        if (!string.IsNullOrWhiteSpace(argument))
        {
            try
            {
                using var document = JsonDocument.Parse(argument);
                if (document.RootElement.TryGetProperty("tool", out var tool)) requested = tool.GetString()?.Trim() ?? string.Empty;
            }
            catch (JsonException) { requested = argument.Trim(); }
        }
        if (requested.Length > 0)
        {
            if (!IsKnownBuildTool(requested)) return new(false, $"Tool is not allowed: {requested}");
            var resolved = FindOnPath(requested);
            return resolved is null ? new(false, $"Tool is not available on PATH: {requested}") : await RunExecutableAsync(resolved, ["--version"], cancellationToken);
        }

        var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? new[] { "dotnet", "msbuild", "cl", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm", "python", "cmake", "make" }
            : new[] { "dotnet", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm", "python3", "cmake", "make" };
        var found = candidates.Select(tool => (Name: tool, Path: FindOnPath(tool))).Where(item => item.Path is not null).Select(item => $"{item.Name}: {item.Path}").ToArray();
        return new(true, found.Length == 0 ? "No known compilers or build tools found on PATH." : string.Join(Environment.NewLine, found));
    }

    private async Task<ToolResult> BuildAsync(string argument, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(argument);
            var root = document.RootElement;
            var tool = root.GetProperty("tool").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(tool)) return new(false, "Build tool is required.");
            if (!IsKnownBuildTool(tool)) return new(false, $"Build tool is not allowed: {tool}");
            var arguments = root.TryGetProperty("arguments", out var value) ? ParseArguments(value.GetString() ?? "") : [];
            var resolved = FindOnPath(tool);
            return resolved is null ? new(false, $"Build tool is not available on PATH: {tool}") : await RunExecutableAsync(resolved, arguments, cancellationToken);
        }
        catch (JsonException) { return new(false, "Build requires JSON with string properties 'tool' and optional 'arguments'."); }
        catch (KeyNotFoundException) { return new(false, "Build requires JSON with string property 'tool'."); }
        catch (FormatException ex) { return new(false, ex.Message); }
    }

    private async Task<ToolResult> RunExecutableAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(executable)) return new(false, "Executable is required.");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            && (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
            return new(false, $"Batch script cannot be executed directly: {executable}");

        var startInfo = new ProcessStartInfo { FileName = executable, WorkingDirectory = _policy.WorkingDirectory ?? Environment.CurrentDirectory, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var value in arguments) startInfo.ArgumentList.Add(value);
        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null) return new(false, $"Failed to start executable: {executable}");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_commandTimeout);
            var outputTask = ReadLimitedAsync(process.StandardOutput, timeout.Token);
            var errorTask = ReadLimitedAsync(process.StandardError, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            var error = await errorTask;
            var combined = string.IsNullOrWhiteSpace(error) ? output : output + Environment.NewLine + error;
            return new(process.ExitCode == 0, LimitOutput(combined));
        }
        catch (OperationCanceledException)
        {
            try { process?.Kill(entireProcessTree: true); } catch { }
            return new(false, cancellationToken.IsCancellationRequested ? "Command canceled." : "Command timed out.");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private static bool IsKnownBuildTool(string tool)
        => !string.IsNullOrWhiteSpace(tool)
            && tool.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0
            && KnownBuildTools.Contains(tool, StringComparer.OrdinalIgnoreCase);

    private static string? FindOnPath(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate)) return candidate;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                foreach (var extension in new[] { ".exe", ".cmd", ".bat" })
                    if (File.Exists(candidate + extension)) return candidate + extension;
        }
        return null;
    }

    private static string? ResolveExecutable(string token)
    {
        if (token.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
            return File.Exists(token) ? Path.GetFullPath(token) : null;
        return FindOnPath(token);
    }

    private async Task<ToolResult> FileSystemAsync(string argument, CancellationToken cancellationToken)
    {
        argument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(argument)) return new(false, "Filesystem argument is required.");
        var allowed = GetAllowedPath(argument);
        if (allowed.Error is not null) return new(false, allowed.Error);
        var path = allowed.FullPath;
        if (Directory.Exists(path)) return new(true, string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(path).Take(100)));
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            using var reader = new StreamReader(stream);
            return new(true, await ReadLimitedAsync(reader, cancellationToken));
        }
        return new(false, $"Path not found: {path}");
    }

    private async Task<ToolResult> FileReadAsync(string argument, CancellationToken cancellationToken)
    {
        var pathArgument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(pathArgument)) return new(false, "File path is required.");
        var path = GetAllowedPath(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        if (!File.Exists(path.FullPath)) return new(false, $"File not found: {path.FullPath}");
        if (Directory.Exists(path.FullPath)) return new(false, $"Path is a directory, not a file: {path.FullPath}");
        using var stream = File.OpenRead(path.FullPath);
        using var reader = new StreamReader(stream);
        return new(true, await ReadLimitedAsync(reader, cancellationToken));
    }

    private async Task<ToolResult> FileSystemWriteAsync(string argument, CancellationToken cancellationToken)
    {
        if (!TryGetJsonStringProperties(argument, out var pathArgument, out var content, "path", "content"))
            return new(false, "Filesystem write requires JSON with string properties 'path' and 'content'.");

        var path = GetAllowedPath(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        var directory = Path.GetDirectoryName(path.FullPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path.FullPath, content, cancellationToken);
        return new(true, $"Wrote {content.Length} characters to {path.FullPath}");
    }

    private Task<ToolResult> FileSystemMakeDirectoryAsync(string argument, CancellationToken cancellationToken)
    {
        var pathArgument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(pathArgument)) return Task.FromResult(new ToolResult(false, "Filesystem directory path is required."));
        var path = GetAllowedPath(pathArgument);
        if (path.Error is not null) return Task.FromResult(new ToolResult(false, path.Error));
        Directory.CreateDirectory(path.FullPath);
        return Task.FromResult(new ToolResult(true, $"Created directory {path.FullPath}"));
    }

    private (string FullPath, string? Error) GetAllowedPath(string value)
    {
        var path = Path.GetFullPath(value, _policy.WorkingDirectory ?? Environment.CurrentDirectory);
        var resolvedPath = ResolveExistingLinks(path);
        if (!_policy.UnrestrictedTools && _policy.AllowedDirectories.Count > 0 && !_policy.AllowedDirectories.Any(directory => IsWithin(resolvedPath, directory)))
            return (resolvedPath, DescribeOutsidePath(path));
        return (resolvedPath, null);
    }

    private static bool TryGetJsonStringProperties(string value, out string path, out string content, string pathProperty, string contentProperty)
    {
        path = content = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(pathProperty, out var pathElement) || pathElement.ValueKind != JsonValueKind.String
                || !root.TryGetProperty(contentProperty, out var contentElement) || contentElement.ValueKind != JsonValueKind.String)
                return false;
            path = pathElement.GetString() ?? string.Empty;
            content = contentElement.GetString() ?? string.Empty;
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static bool TryGetJsonStringProperties(string value, out string path, string pathProperty)
    {
        path = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(value);
            if (!document.RootElement.TryGetProperty(pathProperty, out var property) || property.ValueKind != JsonValueKind.String) return false;
            path = property.GetString()?.Trim() ?? string.Empty;
            return path.Length > 0;
        }
        catch (JsonException) { return false; }
    }

    private static string? TryGetJsonProperty(string value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimStart()[0] != '{') return null;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException) { return null; }
    }

    private static ToolResult ProcessList() => new(true, string.Join(Environment.NewLine, Process.GetProcesses().OrderBy(x => x.ProcessName).Select(x => $"{x.Id}\t{x.ProcessName}").Take(200)));

    private async Task<ToolResult> RunCommandAsync(string command, CancellationToken cancellationToken)
    {
        command = GetStructuredArgument(command, "command");
        if (string.IsNullOrWhiteSpace(command))
            return new(false, "Command is not allowed: empty command");

        List<string> arguments;
        bool hasShellComposition;
        try { arguments = ParseArguments(command, out hasShellComposition); }
        catch (FormatException ex) { return new(false, ex.Message); }

        if (hasShellComposition) return new(false, $"Command is not allowed: {command}");
        if (arguments.Count == 0) return new(false, "Command is not allowed: empty command");

        var commandName = arguments[0];
        if (!_policy.UnrestrictedTools)
        {
            if (_policy.AllowedCommandPrefixes.Count == 0
                || !_policy.AllowedCommandPrefixes.Any(prefix => commandName.Equals(prefix, StringComparison.OrdinalIgnoreCase)))
                return new(false, $"Command is not allowed: {command}");

            if (commandName.Contains(Path.DirectorySeparatorChar) || commandName.Contains(Path.AltDirectorySeparatorChar))
                return new(false, $"Command is not allowed: {command}");
        }

        var executable = ResolveExecutable(commandName);
        if (executable is null) return new(false, $"Executable is not available: {commandName}");

        return await RunExecutableAsync(executable, arguments.Skip(1).ToArray(), cancellationToken);
    }

    private Task<ToolResult> RunGitAsync(string subcommand, string argument, CancellationToken cancellationToken)
    {
        var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
        if (tokens is null) return Task.FromResult(new ToolResult(false, "Git argument contains an unclosed quote."));
        var validation = ValidateGitForbiddenOptions(tokens) ?? ValidateGitOutputOptions(tokens);
        if (validation is not null) return Task.FromResult(new ToolResult(false, validation));
        var git = FindOnPath("git");
        if (git is null) return Task.FromResult(new ToolResult(false, "git executable is not available on PATH."));
        return RunExecutableAsync(git, BuildGitArguments([subcommand, .. tokens], subcommand), cancellationToken);
    }

    private Task<ToolResult> RunGitCommandAsync(string argument, CancellationToken cancellationToken)
    {
        var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
        if (tokens is null) return Task.FromResult(new ToolResult(false, "Git command contains an unclosed quote."));
        if (tokens.Count == 0) return Task.FromResult(new ToolResult(false, "Git command is required."));

        var operation = GetGitOperation(tokens);
        if (operation.Subcommand is null)
            return Task.FromResult(new ToolResult(false, "Git subcommand is required."));
        if (!GitAllowedSubcommands.Contains(operation.Subcommand))
            return Task.FromResult(new ToolResult(false, $"Git subcommand is not allowed: {operation.Subcommand}"));

        var validation = ValidateGitForbiddenOptions(tokens)
            ?? ValidateGitGlobalOptions(tokens)
            ?? ValidateGitOutputOptions(tokens);
        if (validation is not null) return Task.FromResult(new ToolResult(false, validation));

        var git = FindOnPath("git");
        if (git is null) return Task.FromResult(new ToolResult(false, "git executable is not available on PATH."));
        return RunExecutableAsync(git, BuildGitArguments(tokens, operation.Subcommand), cancellationToken);
    }

    private static string? ValidateGitForbiddenOptions(IReadOnlyList<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token == "--") break;
            if (GitForbiddenOptions.Contains(token)
                || token == "-c"
                || (token.Length > 1 && token[0] == '-' && token[1] == 'c' && !token.StartsWith("--", StringComparison.Ordinal)))
                return $"Git option is not allowed: {token}";
            foreach (var prefix in GitForbiddenOptionPrefixes)
                if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return $"Git option is not allowed: {token}";
        }

        return null;
    }

    internal static List<string> BuildGitArguments(IReadOnlyList<string> arguments, string? subcommand)
    {
        var result = new List<string> { "-c", $"core.hooksPath={EmptyHooksDirectory.Value}" };
        if (subcommand is null || !GitDiffLikeSubcommands.Contains(subcommand))
        {
            result.AddRange(arguments);
            return result;
        }

        var separator = -1;
        for (var index = 0; index < arguments.Count; index++)
            if (arguments[index] == "--") { separator = index; break; }

        if (separator < 0)
        {
            result.AddRange(arguments);
            result.Add("--no-ext-diff");
            result.Add("--no-textconv");
        }
        else
        {
            result.AddRange(arguments.Take(separator));
            result.Add("--no-ext-diff");
            result.Add("--no-textconv");
            result.AddRange(arguments.Skip(separator));
        }

        return result;
    }

    private string? ValidateGitOutputOptions(IReadOnlyList<string> tokens)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Equals("--output", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= tokens.Count) return "Git option requires a value: --output";
                var check = GetAllowedPath(tokens[++index]);
                if (check.Error is not null) return check.Error;
            }
            else if (token.StartsWith("--output=", StringComparison.OrdinalIgnoreCase))
            {
                var value = token[(token.IndexOf('=') + 1)..];
                var check = GetAllowedPath(value);
                if (check.Error is not null) return check.Error;
            }
        }

        return null;
    }

    private string? ValidateGitGlobalOptions(IReadOnlyList<string> tokens)
    {
        if (_policy.UnrestrictedTools) return null;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--") break;
            if (!token.StartsWith("-", StringComparison.Ordinal)) break;

            if (GitForbiddenGlobalOptions.Contains(token))
                return $"Git global option is not allowed: {token}";

            if (token.StartsWith("--config-env=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--exec-path=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--upload-pack=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--receive-pack=", StringComparison.OrdinalIgnoreCase))
                return $"Git global option is not allowed: {token}";

            if (token is "-C" or "--git-dir" or "--work-tree")
            {
                if (index + 1 >= tokens.Count) return $"Git option requires a value: {token}";
                var check = GetAllowedPath(tokens[++index]);
                if (check.Error is not null) return check.Error;
                continue;
            }

            if (token.StartsWith("--git-dir=", StringComparison.OrdinalIgnoreCase) || token.StartsWith("--work-tree=", StringComparison.OrdinalIgnoreCase))
            {
                var value = token[(token.IndexOf('=') + 1)..];
                var check = GetAllowedPath(value);
                if (check.Error is not null) return check.Error;
                continue;
            }

            if (GitGlobalOptionsWithValue.Contains(token)) index++;
        }

        return null;
    }

    private static string GetStructuredArgument(string value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimStart()[0] != '{') return value;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? string.Empty
                : value;
        }
        catch (JsonException)
        {
            return value;
        }
    }

    private static List<string>? TryParseArguments(string command)
    {
        try { return ParseArguments(command, out _); }
        catch (FormatException) { return null; }
    }

    internal static List<string> ParseArguments(string command) => ParseArguments(command, out _);

    internal static List<string> ParseArguments(string command, out bool hasShellComposition)
    {
        hasShellComposition = false;
        var arguments = new List<string>();
        var windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var index = 0;
        while (index < command.Length)
        {
            var character = command[index];
            if (char.IsWhiteSpace(character))
            {
                if (character is '\r' or '\n') hasShellComposition = true;
                index++;
                continue;
            }

            var current = new StringBuilder();
            var inQuotes = false;
            var quote = '\0';
            while (index < command.Length)
            {
                character = command[index];
                if (!inQuotes && char.IsWhiteSpace(character))
                {
                    if (character is '\r' or '\n') hasShellComposition = true;
                    break;
                }

                if (character == '"')
                {
                    if (windows && inQuotes && quote == '"' && index + 1 < command.Length && command[index + 1] == '"')
                    {
                        current.Append('"');
                        index += 2;
                        continue;
                    }

                    if (!inQuotes)
                    {
                        inQuotes = true;
                        quote = '"';
                        index++;
                        continue;
                    }

                    if (quote == '"')
                    {
                        inQuotes = false;
                        quote = '\0';
                        index++;
                        continue;
                    }

                    current.Append(character);
                    index++;
                    continue;
                }

                if (!windows && character == '\'')
                {
                    if (!inQuotes)
                    {
                        inQuotes = true;
                        quote = '\'';
                        index++;
                        continue;
                    }

                    if (quote == '\'')
                    {
                        inQuotes = false;
                        quote = '\0';
                        index++;
                        continue;
                    }

                    current.Append(character);
                    index++;
                    continue;
                }

                if (character == '\\')
                {
                    if (windows)
                    {
                        var slashCount = 0;
                        while (index < command.Length && command[index] == '\\')
                        {
                            slashCount++;
                            index++;
                        }

                        if (index < command.Length && command[index] == '"')
                        {
                            current.Append('\\', slashCount / 2);
                            if (slashCount % 2 == 0)
                            {
                                inQuotes = !inQuotes;
                                quote = inQuotes ? '"' : '\0';
                            }
                            else current.Append('"');
                            index++;
                            continue;
                        }

                        current.Append('\\', slashCount);
                        continue;
                    }

                    if (quote == '\'')
                    {
                        current.Append('\\');
                        index++;
                        continue;
                    }

                    index++;
                    if (index < command.Length)
                    {
                        current.Append(command[index]);
                        index++;
                    }
                    continue;
                }

                if (!inQuotes && IsShellCompositionCharacter(character)) hasShellComposition = true;

                current.Append(character);
                index++;
            }

            if (inQuotes) throw new FormatException("Command contains an unclosed quote");
            arguments.Add(current.ToString());
        }

        return arguments;
    }

    private static bool IsShellCompositionCharacter(char character)
        => character is '&' or ';' or '|' or '`' or '$' or '\r' or '\n' or '<' or '>';

    private static string NormalizeKey(string value)
        => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private string DescribeOutsidePath(string path)
    {
        var literalInside = _policy.AllowedDirectories.Any(directory => IsWithinLiteral(path, directory));
        return literalInside
            ? $"Symbolic link in path resolves outside allowed directories: {path}"
            : $"Path is outside allowed directories: {path}";
    }

    private static string ResolveExistingLinks(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo? info = Directory.Exists(current) ? new DirectoryInfo(current) : File.Exists(current) ? new FileInfo(current) : null;
            if (info is null || !info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null) current = Path.GetFullPath(target.FullName);
        }

        return current;
    }

    private async Task<string> ReadLimitedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var maximum = Math.Clamp(_policy.MaxOutputLength, 1, 1_000_000);
        var buffer = new char[Math.Min(maximum, 4096)];
        var output = new char[maximum];
        var length = 0;
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;
            if (length < maximum)
            {
                var copied = Math.Min(read, maximum - length);
                buffer.AsSpan(0, copied).CopyTo(output.AsSpan(length));
                length += copied;
                truncated = copied < read;
            }
            else truncated = true;
        }

        return new string(output, 0, length) + (truncated ? Environment.NewLine + "[output truncated]" : "");
    }

    private static bool IsWithin(string path, string allowedDirectory)
    {
        var fullAllowed = Path.GetFullPath(ResolveExistingLinks(allowedDirectory)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return IsWithinFullPath(Path.GetFullPath(path), fullAllowed);
    }

    private static bool IsWithinLiteral(string path, string allowedDirectory)
    {
        var fullAllowed = Path.GetFullPath(allowedDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return IsWithinFullPath(Path.GetFullPath(path), fullAllowed);
    }

    internal static bool IsWithinFullPath(string fullPath, string fullAllowed)
        => fullPath.Equals(fullAllowed.TrimEnd(Path.DirectorySeparatorChar), PathComparison)
            || fullPath.StartsWith(fullAllowed, PathComparison);

    private string LimitOutput(string output)
    {
        var maximum = Math.Clamp(_policy.MaxOutputLength, 1, 1_000_000);
        return output.Length <= maximum
            ? output
            : output[..maximum] + Environment.NewLine + "[output truncated]";
    }

    private string FormatExternalOutput(string output)
        => "[Untrusted external content]" + Environment.NewLine + LimitOutput(CleanExternalText(output));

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

    private static string CleanExternalText(string value)
        => System.Text.RegularExpressions.Regex.Replace(value, "<[^>]+>", string.Empty).Trim();
}

public sealed record ToolRegistration(string Description, Func<string, CancellationToken, Task<ToolResult>> Handler);

public sealed record ToolPolicy(
    IReadOnlyList<string>? AllowedDirectories = null,
    IReadOnlyList<string>? AllowedCommandPrefixes = null,
    IReadOnlyList<string>? ConfirmationRequiredTools = null,
    IReadOnlyList<string>? EnabledTools = null,
    int MaxOutputLength = 32_000,
    bool AllowNetwork = false,
    bool UnrestrictedTools = false,
    string? WebSearchUrl = null)
{
    public IReadOnlyList<string> AllowedDirectories { get; init; } = AllowedDirectories ?? [Environment.CurrentDirectory];
    public IReadOnlyList<string> AllowedCommandPrefixes { get; init; } = AllowedCommandPrefixes ?? [];
    public IReadOnlyList<string> ConfirmationRequiredTools { get; init; } = ConfirmationRequiredTools ?? ["filesystem_write", "file_write", "build", "command", "terminal", "git_add", "git_commit", "git_push", "git_reset", "git_checkout", "project_test"];
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? ["filesystem", "filesystem_write", "filesystem_mkdir", "file_read", "file_write", "project_analyzer", "project_docs_search", "project_test", "process", "command", "terminal", "toolchain", "build", "git_status", "git_diff", "git_log", "git_branch", "git_show", "git_add", "git_commit", "git_push", "git_reset", "git_checkout", "git", "github", "web_search"];
    public string? WorkingDirectory { get; init; }
}

public interface IToolApproval
{
    Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken);
}

public enum ToolApprovalDecision { Reject, AllowOnce, AlwaysAllow }

public interface IToolApprovalPrompt
{
    Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken);
}

public sealed class ToolApprovalPolicy(IToolApprovalPrompt prompt) : IToolApproval
{
    private readonly HashSet<string> _alwaysAllowed = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        var key = AgentTools.BuildApprovalKey(toolName, argument);
        if (_alwaysAllowed.Contains(key)) return true;

        var decision = await prompt.PromptAsync(toolName, argument, cancellationToken);
        if (decision == ToolApprovalDecision.AlwaysAllow)
        {
            // High-risk operations are approved only for the current invocation.
            if (!AgentTools.AllowsAlwaysApproval(toolName, argument)) return true;
            _alwaysAllowed.Add(key);
        }

        return decision != ToolApprovalDecision.Reject;
    }
}
