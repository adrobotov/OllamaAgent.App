using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;

namespace OllamaAgent.App;

public sealed class AgentTools
{
    private readonly HttpClient _http;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _webSearchTimeout;
    private readonly ToolPolicy _policy;
    private readonly IToolApproval? _approval;
    private readonly IReadOnlyDictionary<string, ToolRegistration> _registry;

    public AgentTools(HttpClient? http = null, TimeSpan? commandTimeout = null, ToolPolicy? policy = null, IToolApproval? approval = null, TimeSpan? webSearchTimeout = null)
    {
        _http = http ?? new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OllamaAgent/1.0");
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(30);
        _webSearchTimeout = webSearchTimeout ?? TimeSpan.FromSeconds(15);
        _policy = policy ?? new ToolPolicy();
        _approval = approval;
        _registry = CreateRegistry();
    }

    public IReadOnlyList<string> Names => _registry.Keys.ToArray();
    public static string BuildToolPreview(string name, string argument)
    {
        var trimmed = argument.Trim();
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
        if (!name.Equals("git", StringComparison.OrdinalIgnoreCase) && !name.Equals("github", StringComparison.OrdinalIgnoreCase)) return false;
        var command = argument.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return command.ToLowerInvariant() is "add" or "commit" or "push" or "reset" or "checkout" or "switch" or "merge" or "rebase" or "clean" or "cherry-pick" or "revert" or "stash" or "rm" or "mv";
    }

    public IReadOnlyList<ToolDefinition> Definitions => GetDefinitions(_policy.EnabledTools);

    public IReadOnlyList<ToolDefinition> GetDefinitions(IEnumerable<string> enabledNames) => _registry.Keys.Intersect(enabledNames, StringComparer.OrdinalIgnoreCase).Where(name => _policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)).Select(name => new ToolDefinition("function", new ToolFunction(name, _registry[name].Description, new ToolParameters("object", new Dictionary<string, ToolProperty>
    {
        ["argument"] = new("string", "Tool argument")
    }, ["argument"])))).ToArray();

    public async Task<ToolResult> ExecuteAsync(string name, string argument, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!_policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase))
                return new(false, $"Tool is disabled: {name}");

            if (name.Equals("web_search", StringComparison.OrdinalIgnoreCase) && !_policy.AllowNetwork)
                return new(false, "Network access is disabled by tool policy.");

            if (RequiresApproval(name, argument))
            {
                if (_approval is null || !await _approval.ConfirmAsync(name, argument, cancellationToken))
                    return new(false, $"Tool execution requires approval: {name}");
            }

            return _registry.TryGetValue(name, out var registration)
                ? await registration.Handler(argument, cancellationToken)
                : new(false, $"Unknown tool: {name}");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private IReadOnlyDictionary<string, ToolRegistration> CreateRegistry() => new Dictionary<string, ToolRegistration>(StringComparer.OrdinalIgnoreCase)
    {
        ["filesystem"] = new("Read a file or list a directory. Read-only.", FileSystemAsync),
        ["filesystem_write"] = new("Write a UTF-8 file. Argument JSON: {path, content}.", FileSystemWriteAsync),
        ["filesystem_mkdir"] = new("Create a directory. Argument JSON: {path}.", FileSystemMakeDirectoryAsync),
        ["file_read"] = new("Read a UTF-8 text file. Argument JSON: {path}.", FileReadAsync),
        ["file_write"] = new("Write a UTF-8 text file. Argument JSON: {path, content}.", FileSystemWriteAsync),
        ["project_analyzer"] = new("Inspect a project directory without executing commands. Argument JSON: {path} optional.", ProjectAnalyzerAsync),
        ["project_docs_search"] = new("Search project documentation and source text. Argument JSON: {query, path}.", ProjectDocsSearchAsync),
        ["project_test"] = new("Run dotnet test for one project or solution after approval. Argument JSON: {path}.", ProjectTestAsync),
        ["process"] = new("List running processes.", (argument, _) => Task.FromResult(ProcessList())),
        ["command"] = new("Execute one allowed executable directly and return its output. Runtime: " + PlatformCommandGuidance(), RunCommandAsync),
        ["terminal"] = new("Execute an allowed terminal command and return its output.", RunCommandAsync),
        ["toolchain"] = new("Discover compilers and build tools available on PATH. Optionally pass a tool name to run its version command.", ToolchainAsync),
        ["build"] = new("Run a compiler or build tool resolved from PATH. Argument JSON: {tool, arguments}.", BuildAsync),
        ["git_status"] = new("Read git working tree status.", (argument, cancellationToken) => RunCommandAsync("git status " + argument, cancellationToken)),
        ["git_diff"] = new("Read git diff.", (argument, cancellationToken) => RunCommandAsync("git diff " + argument, cancellationToken)),
        ["git_log"] = new("Read git commit history.", (argument, cancellationToken) => RunCommandAsync("git log " + argument, cancellationToken)),
        ["git_branch"] = new("Read git branches.", (argument, cancellationToken) => RunCommandAsync("git branch " + argument, cancellationToken)),
        ["git_show"] = new("Read a git object or commit.", (argument, cancellationToken) => RunCommandAsync("git show " + argument, cancellationToken)),
        ["git_add"] = new("Stage files in git. Requires approval.", (argument, cancellationToken) => RunCommandAsync("git add " + argument, cancellationToken)),
        ["git_commit"] = new("Create a git commit. Requires approval.", (argument, cancellationToken) => RunCommandAsync("git commit " + argument, cancellationToken)),
        ["git_push"] = new("Push git commits to a remote. Requires approval.", (argument, cancellationToken) => RunCommandAsync("git push " + argument, cancellationToken)),
        ["git_reset"] = new("Reset git state. Requires approval.", (argument, cancellationToken) => RunCommandAsync("git reset " + argument, cancellationToken)),
        ["git_checkout"] = new("Change git checkout or branch. Requires approval.", (argument, cancellationToken) => RunCommandAsync("git checkout " + argument, cancellationToken)),
        ["git"] = new("Execute an allowed git command. Write operations require approval.", (argument, cancellationToken) => RunCommandAsync("git " + argument, cancellationToken)),
        ["github"] = new("Execute an allowed git command. Write operations require approval.", (argument, cancellationToken) => RunCommandAsync("git " + argument, cancellationToken)),
        ["web_search"] = new("Search the public web.", SearchAsync)
    };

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
                if (Directory.Exists(entry))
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
            ? "Windows. Use Windows paths and commands. Use one command per tool call; use filesystem tools for files and directories. Compilers and build tools are available through the toolchain and build tools."
            : $"{RuntimeInformation.OSDescription}. Use one command per tool call; use filesystem tools for files and directories. Use the toolchain and build tools for compiler invocations.";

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
            return new(false, cancellationToken.IsCancellationRequested ? "Build canceled." : "Build timed out.");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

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

    private async Task<ToolResult> FileSystemAsync(string argument, CancellationToken cancellationToken)
    {
        argument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(argument)) return new(false, "Filesystem argument is required.");
        var path = Path.GetFullPath(argument, _policy.WorkingDirectory ?? Environment.CurrentDirectory);
        var resolvedPath = ResolveExistingLinks(path);
        if (!_policy.UnrestrictedTools && _policy.AllowedDirectories.Count > 0 && !_policy.AllowedDirectories.Any(directory => IsWithin(resolvedPath, directory)))
            return new(false, DescribeOutsidePath(path));

        if (Directory.Exists(path)) return new(true, string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(path).Take(100)));
        if (File.Exists(path))
        {
            await using var stream = File.OpenRead(path);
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
        await using var stream = File.OpenRead(path.FullPath);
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
            return (path, DescribeOutsidePath(path));
        return (path, null);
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

    private static ToolResult ProcessList() => new(true, string.Join(Environment.NewLine, Process.GetProcesses().OrderBy(x => x.ProcessName).Select(x => $"{x.Id}\t{x.ProcessName}").Take(200)));

    private async Task<ToolResult> RunCommandAsync(string command, CancellationToken cancellationToken)
    {
        command = GetStructuredArgument(command, "command");
        if (string.IsNullOrWhiteSpace(command))
            return new(false, "Command is not allowed: empty command");

        if (!_policy.UnrestrictedTools)
        {
            List<string> arguments;
            try { arguments = ParseArguments(command); }
            catch (FormatException ex) { return new(false, ex.Message); }
            var commandName = arguments.FirstOrDefault();
            if (commandName is null
                || _policy.AllowedCommandPrefixes.Count == 0
                || !_policy.AllowedCommandPrefixes.Any(prefix => commandName.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                || command.IndexOfAny(['&', ';', '|', '`', '$', '\r', '\n', '<', '>']) >= 0
                || commandName.Contains(Path.DirectorySeparatorChar) || commandName.Contains(Path.AltDirectorySeparatorChar))
                return new(false, $"Command is not allowed: {command}");
        }

        var startInfo = CreateProcessStartInfo(NormalizeShellCommand(command));
        if (!_policy.UnrestrictedTools
            && startInfo.FileName.Contains(Path.DirectorySeparatorChar)
            && !IsPlatformShell(startInfo.FileName))
            return new(false, $"Command is not allowed: {command}");

        startInfo.WorkingDirectory = _policy.WorkingDirectory ?? Environment.CurrentDirectory;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;
        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null) return new(false, "Failed to start command.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_commandTimeout);
            var outputTask = ReadLimitedAsync(process.StandardOutput, timeout.Token);
            var errorTask = ReadLimitedAsync(process.StandardError, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            var error = await errorTask;
            return process.ExitCode == 0 ? new(true, LimitOutput(output)) : new(false, LimitOutput(error.Length == 0 ? output : error));
        }
        catch (OperationCanceledException)
        {
            try { process?.Kill(entireProcessTree: true); } catch { }
            if (!cancellationToken.IsCancellationRequested)
                return new(false, "Command timed out.");
            return new(false, "Command canceled.");
        }
        catch (Exception ex)
        {
            return new(false, ex.Message);
        }
    }

    private static ProcessStartInfo CreateProcessStartInfo(string command)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            && TryGetPowerShellScript(command, out var script))
        {
            return new ProcessStartInfo
            {
                FileName = "powershell.exe",
                ArgumentList = { "-NoProfile", "-Command", script }
            };
        }
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return new ProcessStartInfo { FileName = "cmd.exe", ArgumentList = { "/d", "/s", "/c", command } };
        return new ProcessStartInfo { FileName = "/bin/sh", ArgumentList = { "-c", command } };
    }

    private static bool IsPlatformShell(string fileName)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? fileName.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            : fileName.Equals("/bin/sh", StringComparison.Ordinal);

    private static bool TryGetPowerShellScript(string command, out string script)
    {
        script = string.Empty;
        var trimmed = command.Trim();
        var commandIndex = trimmed.IndexOf("-Command", StringComparison.OrdinalIgnoreCase);
        if (commandIndex <= 0) return false;
        var executable = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)[0];
        if (!executable.Equals("powershell", StringComparison.OrdinalIgnoreCase)
            && !executable.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            && !executable.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            && !executable.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
            return false;
        script = trimmed[(commandIndex + "-Command".Length)..].Trim().Replace("\\\"", "\"", StringComparison.Ordinal);
        if (script.Length >= 2 && ((script[0] == '"' && script[^1] == '"') || (script[0] == '\'' && script[^1] == '\'')))
            script = script[1..^1];
        return script.Length > 0;
    }

    private static string NormalizeShellCommand(string command)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return command;
        var firstToken = command.TrimStart().Split([' ', '\t', '\r', '\n'], 2)[0];
        if (!firstToken.Equals("powershell", StringComparison.OrdinalIgnoreCase)
            && !firstToken.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            && !firstToken.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            && !firstToken.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
            return command;
        return command.Replace("\\\"", "\"", StringComparison.Ordinal);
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

    private static List<string> ParseArguments(string command)
    {
        var arguments = new List<string>();
        var current = new System.Text.StringBuilder();
        var quote = '\0';
        var escaped = false;
        foreach (var character in command.Trim())
        {
            if (escaped) { current.Append(character); escaped = false; continue; }
            if (character == '\\' && quote != '\'') { escaped = true; continue; }
            if (quote != '\0')
            {
                if (character == quote) quote = '\0'; else current.Append(character);
                continue;
            }
            if (character is '\'' or '"') { quote = character; continue; }
            if (char.IsWhiteSpace(character))
            {
                if (current.Length > 0) { arguments.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(character);
        }
        if (escaped) current.Append('\\');
        if (quote != '\0') throw new FormatException("Command contains an unclosed quote");
        if (current.Length > 0) arguments.Add(current.ToString());
        return arguments;
    }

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
        var buffer = new char[Math.Min(Math.Max(_policy.MaxOutputLength, 1), 4096)];
        var output = new char[Math.Max(_policy.MaxOutputLength, 1)];
        var length = 0;
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;
            if (length < _policy.MaxOutputLength)
            {
                var copied = Math.Min(read, _policy.MaxOutputLength - length);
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

    private static bool IsWithinFullPath(string fullPath, string fullAllowed)
        => fullPath.Equals(fullAllowed.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullAllowed, StringComparison.OrdinalIgnoreCase);

    private string LimitOutput(string output) => output.Length <= _policy.MaxOutputLength
        ? output
        : output[.._policy.MaxOutputLength] + Environment.NewLine + "[output truncated]";

    private string FormatExternalOutput(string output)
        => "[Untrusted external content]" + Environment.NewLine + LimitOutput(CleanExternalText(output));

    private async Task<ToolResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_webSearchTimeout);
        var json = await _http.GetStringAsync("https://api.duckduckgo.com/?q=" + Uri.EscapeDataString(query) + "&format=json&no_html=1", timeout.Token);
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
    bool UnrestrictedTools = false)
{
    public IReadOnlyList<string> AllowedDirectories { get; init; } = AllowedDirectories ?? [Environment.CurrentDirectory];
    public IReadOnlyList<string> AllowedCommandPrefixes { get; init; } = AllowedCommandPrefixes ?? ["go"];
    public IReadOnlyList<string> ConfirmationRequiredTools { get; init; } = ConfirmationRequiredTools ?? ["git_add", "git_commit", "git_push", "git_reset", "git_checkout", "project_test"];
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
        if (_alwaysAllowed.Contains(toolName)) return true;

        var decision = await prompt.PromptAsync(toolName, argument, cancellationToken);
        if (decision == ToolApprovalDecision.AlwaysAllow) _alwaysAllowed.Add(toolName);
        return decision != ToolApprovalDecision.Reject;
    }
}
