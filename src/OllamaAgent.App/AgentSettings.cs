using System.Text.Json;

namespace OllamaAgent.App;

public sealed record AgentSettings(
    string OllamaEndpoint = "http://localhost:11434/",
    string Model = "llama3.2",
    int CommandTimeoutSeconds = 30,
    string WorkingDirectory = "",
    ToolPolicy? ToolPolicy = null)
{
    public ToolPolicy ToolPolicy { get; init; } = ToolPolicy ?? new();

    public static async Task<AgentSettings> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return new();
        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<AgentSettings>(stream, cancellationToken: cancellationToken) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    public ToolPolicy CreateToolPolicy()
        => string.IsNullOrWhiteSpace(WorkingDirectory)
            ? ToolPolicy
            : ToolPolicy with { AllowedDirectories = [Path.GetFullPath(WorkingDirectory)] };

    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, this, new JsonSerializerOptions { WriteIndented = true }, cancellationToken);
    }
}
