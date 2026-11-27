using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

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
    public bool RequiresApproval(string name) => _policy.ConfirmationRequiredTools.Contains(name, StringComparer.OrdinalIgnoreCase);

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

            if (_policy.ConfirmationRequiredTools.Contains(name, StringComparer.OrdinalIgnoreCase))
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
        ["process"] = new("List running processes.", (argument, _) => Task.FromResult(ProcessList())),
        ["command"] = new("Execute one allowed executable directly and return its output. Runtime: " + PlatformCommandGuidance(), RunCommandAsync),
        ["terminal"] = new("Execute an allowed terminal command and return its output.", RunCommandAsync),
        ["git"] = new("Execute an allowed git command and return its output.", (argument, cancellationToken) => RunCommandAsync("git " + argument, cancellationToken)),
        ["github"] = new("Execute an allowed git command and return its output.", (argument, cancellationToken) => RunCommandAsync("git " + argument, cancellationToken)),
        ["web_search"] = new("Search the public web.", SearchAsync)
    };

    private static string PlatformCommandGuidance()
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "Windows. Use cmd.exe/PowerShell syntax only when explicitly allowed, but do not use shell operators such as &&, ||, >, <, ;, pipes, cd, or backticks. Execute one command per tool call; use filesystem tools for files and directories. Prefer Windows commands such as mkdir or dotnet.exe, not Linux paths like /tmp."
            : $"{RuntimeInformation.OSDescription}. Execute one command per tool call; do not use shell operators such as &&, ||, >, <, ;, pipes, cd, or backticks. Use filesystem tools for files and directories.";

    private async Task<ToolResult> FileSystemAsync(string argument, CancellationToken cancellationToken)
    {
        argument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(argument)) return new(false, "Filesystem argument is required.");
        var path = Path.GetFullPath(argument, _policy.WorkingDirectory ?? Environment.CurrentDirectory);
        if (!_policy.UnrestrictedTools && ContainsReparsePoint(path))
            return new(false, $"Symbolic links and reparse points are not allowed: {path}");

        if (!_policy.UnrestrictedTools && _policy.AllowedDirectories.Count > 0 && !_policy.AllowedDirectories.Any(directory => IsWithin(path, directory)))
            return new(false, $"Path is outside allowed directories: {path}");

        if (Directory.Exists(path)) return new(true, string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(path).Take(100)));
        if (File.Exists(path))
        {
            await using var stream = File.OpenRead(path);
            using var reader = new StreamReader(stream);
            return new(true, await ReadLimitedAsync(reader, cancellationToken));
        }
        return new(false, $"Path not found: {path}");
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
        if (!_policy.UnrestrictedTools && ContainsReparsePoint(path)) return (path, $"Symbolic links and reparse points are not allowed: {path}");
        if (!_policy.UnrestrictedTools && _policy.AllowedDirectories.Count > 0 && !_policy.AllowedDirectories.Any(directory => IsWithin(path, directory)))
            return (path, $"Path is outside allowed directories: {path}");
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

        var startInfo = CreateProcessStartInfo(command);
        if (!_policy.UnrestrictedTools && startInfo.FileName.Contains(Path.DirectorySeparatorChar))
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
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return new ProcessStartInfo { FileName = "cmd.exe", ArgumentList = { "/d", "/s", "/c", command } };
        return new ProcessStartInfo { FileName = "/bin/sh", ArgumentList = { "-c", command } };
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

    private bool ContainsReparsePoint(string path)
    {
        var current = Path.GetPathRoot(path)!;
        foreach (var part in path[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (File.Exists(current) && new FileInfo(current).Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            if (Directory.Exists(current) && new DirectoryInfo(current).Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
        }

        return false;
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
        var fullAllowed = Path.GetFullPath(allowedDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.Equals(fullAllowed.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullAllowed, StringComparison.OrdinalIgnoreCase);
    }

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
    bool UnrestrictedTools = true)
{
    public IReadOnlyList<string> AllowedDirectories { get; init; } = AllowedDirectories ?? [Environment.CurrentDirectory];
    public IReadOnlyList<string> AllowedCommandPrefixes { get; init; } = AllowedCommandPrefixes ?? ["go"];
    public IReadOnlyList<string> ConfirmationRequiredTools { get; init; } = ConfirmationRequiredTools ?? [];
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? ["filesystem", "filesystem_write", "filesystem_mkdir", "process", "command", "terminal", "git", "github", "web_search"];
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
