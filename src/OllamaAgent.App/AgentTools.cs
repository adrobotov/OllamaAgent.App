using System.Diagnostics;
using System.Text.Json;

namespace OllamaAgent.App;

public sealed class AgentTools
{
    public IReadOnlyList<string> Names => ["filesystem", "process", "command", "terminal", "git", "github", "web_search"];

    public IReadOnlyList<ToolDefinition> Definitions => Names.Select(name => new ToolDefinition("function", new ToolFunction(name, name switch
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
            return name switch
            {
                "filesystem" => FileSystem(argument),
                "process" => ProcessList(),
                "command" or "terminal" => await RunCommandAsync(argument, cancellationToken),
                "git" or "github" => await RunCommandAsync("git " + argument, cancellationToken),
                "web_search" => await SearchAsync(argument, cancellationToken),
                _ => new(false, $"Unknown tool: {name}")
            };
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    private static ToolResult FileSystem(string argument)
    {
        var path = Path.GetFullPath(argument);
        if (Directory.Exists(path)) return new(true, string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(path).Take(100)));
        if (File.Exists(path)) return new(true, File.ReadAllText(path));
        return new(false, $"Path not found: {path}");
    }

    private static ToolResult ProcessList() => new(true, string.Join(Environment.NewLine, Process.GetProcesses().OrderBy(x => x.ProcessName).Select(x => $"{x.Id}\t{x.ProcessName}").Take(200)));

    private static async Task<ToolResult> RunCommandAsync(string command, CancellationToken cancellationToken)
    {
        var shell = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var args = OperatingSystem.IsWindows() ? "/c " + command : "-c \"" + command.Replace("\"", "\\\"") + "\"";
        using var process = new Process { StartInfo = new ProcessStartInfo(shell, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
        process.Start();
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new(process.ExitCode == 0, output + (string.IsNullOrWhiteSpace(error) ? "" : Environment.NewLine + error));
    }

    private static async Task<ToolResult> SearchAsync(string query, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OllamaAgent/1.0");
        var json = await http.GetStringAsync("https://api.duckduckgo.com/?q=" + Uri.EscapeDataString(query) + "&format=json&no_html=1", cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var topics = doc.RootElement.GetProperty("RelatedTopics").EnumerateArray().Take(8).Select(x => x.TryGetProperty("Text", out var t) ? t.GetString() : null).OfType<string>();
        return new(true, string.Join(Environment.NewLine, topics));
    }
}
