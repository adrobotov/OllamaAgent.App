using System.Diagnostics;
using System.Text.Json;

namespace OllamaAgent.App;

public sealed class AgentTools
{
    private readonly HttpClient _http;
    private readonly TimeSpan _commandTimeout;
    private readonly ToolPolicy _policy;
    private readonly IToolApproval? _approval;

    public AgentTools(HttpClient? http = null, TimeSpan? commandTimeout = null, ToolPolicy? policy = null, IToolApproval? approval = null)
    {
        _http = http ?? new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OllamaAgent/1.0");
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(30);
        _policy = policy ?? new ToolPolicy();
        _approval = approval;
    }

    public IReadOnlyList<string> Names => ["filesystem", "process", "command", "terminal", "git", "github", "web_search"];

    public IReadOnlyList<ToolDefinition> Definitions => GetDefinitions(_policy.EnabledTools);

    public IReadOnlyList<ToolDefinition> GetDefinitions(IEnumerable<string> enabledNames) => Names.Intersect(enabledNames, StringComparer.OrdinalIgnoreCase).Where(name => _policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)).Select(name => new ToolDefinition("function", new ToolFunction(name, name switch
    {
        "filesystem" => "Read a file or list a directory.",
        "process" => "List running processes.",
        "web_search" => "Search the public web.",
        _ => "Execute the requested operation and return its output."
    }, new ToolParameters("object", new Dictionary<string, ToolProperty>
    {
        ["argument"] = new("string", "Tool argument")
    }, ["argument"])))).ToArray();

    public async Task<ToolResult> ExecuteAsync(string name, string argument, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!_policy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase))
                return new(false, $"Tool is disabled: {name}");

            if (_policy.ConfirmationRequiredTools.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                if (_approval is null || !await _approval.ConfirmAsync(name, argument, cancellationToken))
                    return new(false, $"Tool execution requires approval: {name}");
            }

            return name switch
            {
                "filesystem" => await FileSystemAsync(argument, cancellationToken),
                "process" => ProcessList(),
                "command" or "terminal" => await RunCommandAsync(argument, cancellationToken),
                "git" or "github" => await RunCommandAsync("git " + argument, cancellationToken),
                "web_search" => await SearchAsync(argument, cancellationToken),
                _ => new(false, $"Unknown tool: {name}")
            };
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private async Task<ToolResult> FileSystemAsync(string argument, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(argument);
        if (ContainsReparsePoint(path))
            return new(false, $"Symbolic links and reparse points are not allowed: {path}");

        if (_policy.AllowedDirectories.Count > 0 && !_policy.AllowedDirectories.Any(directory => IsWithin(path, directory)))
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

    private static ToolResult ProcessList() => new(true, string.Join(Environment.NewLine, Process.GetProcesses().OrderBy(x => x.ProcessName).Select(x => $"{x.Id}\t{x.ProcessName}").Take(200)));

    private async Task<ToolResult> RunCommandAsync(string command, CancellationToken cancellationToken)
    {
        var commandName = command.Trim().Split(' ', 2)[0];
        if (_policy.AllowedCommandPrefixes.Count == 0
            || !_policy.AllowedCommandPrefixes.Any(prefix => commandName.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            || command.IndexOfAny(['&', ';', '|', '`', '$', '\r', '\n', '<', '>']) >= 0)
            return new(false, $"Command is not allowed: {command}");

        var shell = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var args = OperatingSystem.IsWindows() ? "/c " + command : "-c \"" + command.Replace("\"", "\\\"") + "\"";
        using var process = new Process { StartInfo = new ProcessStartInfo(shell, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_commandTimeout);
        try
        {
            var outputTask = ReadLimitedAsync(process.StandardOutput, timeout.Token);
            var errorTask = ReadLimitedAsync(process.StandardError, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            var error = await errorTask;
            return new(process.ExitCode == 0, LimitOutput(output + (string.IsNullOrWhiteSpace(error) ? "" : Environment.NewLine + error)));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return new(false, "Command timed out.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return new(false, "Command canceled.");
        }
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

    private async Task<ToolResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        var json = await _http.GetStringAsync("https://api.duckduckgo.com/?q=" + Uri.EscapeDataString(query) + "&format=json&no_html=1", cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("RelatedTopics", out var relatedTopics))
        {
            var topics = relatedTopics.EnumerateArray().Take(8).Select(x => x.TryGetProperty("Text", out var t) ? t.GetString() : null).OfType<string>();
            var output = string.Join(Environment.NewLine, topics);
            if (!string.IsNullOrWhiteSpace(output)) return new(true, output);
        }

        return root.TryGetProperty("AbstractText", out var abstractText) && abstractText.GetString() is { Length: > 0 } summary
            ? new(true, summary)
            : new(false, "No search results found.");
    }
}

public sealed record ToolPolicy(
    IReadOnlyList<string>? AllowedDirectories = null,
    IReadOnlyList<string>? AllowedCommandPrefixes = null,
    IReadOnlyList<string>? ConfirmationRequiredTools = null,
    IReadOnlyList<string>? EnabledTools = null,
    int MaxOutputLength = 32_000)
{
    public IReadOnlyList<string> AllowedDirectories { get; init; } = AllowedDirectories ?? [Environment.CurrentDirectory];
    public IReadOnlyList<string> AllowedCommandPrefixes { get; init; } = AllowedCommandPrefixes ?? [];
    public IReadOnlyList<string> ConfirmationRequiredTools { get; init; } = ConfirmationRequiredTools ?? [];
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? ["filesystem", "process", "command", "terminal", "git", "github", "web_search"];
}

public interface IToolApproval
{
    Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken);
}
