using System.Text.Json;

namespace OllamaAgent.App;

public sealed record AgentSettings(
    string OllamaEndpoint = "http://localhost:11434/",
    string Model = "llama3.2",
    int CommandTimeoutSeconds = 30,
    string WorkingDirectory = "",
    int MaxHistoryMessages = 100,
    ToolPolicy? ToolPolicy = null,
    string? DefaultProjectId = null)
{
    public ToolPolicy ToolPolicy { get; init; } = ToolPolicy ?? new();

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static async Task<AgentSettings> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return new();
        try
        {
            using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<AgentSettings>(stream, cancellationToken: cancellationToken).ConfigureAwait(false) ?? new();
        }
        catch (JsonException) { return new(); }
        catch (IOException) { return new(); }
        catch (UnauthorizedAccessException) { return new(); }
    }

    public ToolPolicy CreateToolPolicy()
        => string.IsNullOrWhiteSpace(WorkingDirectory)
            ? ToolPolicy
            : ToolPolicy with { AllowedDirectories = [Path.GetFullPath(WorkingDirectory)] };

    public AgentSettings Validate()
    {
        var endpoint = Uri.TryCreate(OllamaEndpoint, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            ? uri.AbsoluteUri.TrimEnd('/') + "/"
            : "http://localhost:11434/";
        return this with
        {
            OllamaEndpoint = endpoint,
            CommandTimeoutSeconds = Math.Clamp(CommandTimeoutSeconds, Constants.MinCommandTimeoutSeconds, Constants.MaxCommandTimeoutSeconds),
            MaxHistoryMessages = Math.Clamp(MaxHistoryMessages, Constants.MinimumHistoryMessages, Constants.MaxHistoryMessagesForPolicy),
            ToolPolicy = ToolPolicy with { MaxOutputLength = Math.Clamp(ToolPolicy.MaxOutputLength, Constants.MinMaxOutputLength, Constants.MaxMaxOutputLength) }
        };
    }

    public static string? SelectAvailableModel(IEnumerable<string> models, string? preferredModel)
    {
        var available = models.Where(model => !string.IsNullOrWhiteSpace(model)).ToArray();
        return available.FirstOrDefault(model => string.Equals(model, preferredModel, StringComparison.OrdinalIgnoreCase))
            ?? available.FirstOrDefault();
    }

    public Task SaveAsync(string path, CancellationToken cancellationToken = default)
        => AtomicFileStore.WriteAsync(path, this, WriteOptions, cancellationToken);
}
