using System.Text.Json;

namespace OllamaAgent.App;

public sealed record AgentSettings(
    string OllamaEndpoint = OllamaAddress.Default,
    string Model = AgentSettings.DefaultModel,
    int CommandTimeoutSeconds = 30,
    string WorkingDirectory = "",
    int MaxHistoryMessages = 100,
    ToolPolicy? ToolPolicy = null,
    string? DefaultProjectId = null,
    int SchemaVersion = AgentSettings.CurrentSchemaVersion)
{
    /// <summary>Schema version written by the current build; older files are migrated on load.</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>Model selected when the user has not picked one and the settings file names none.</summary>
    public const string DefaultModel = "llama3.2";

    public ToolPolicy ToolPolicy { get; init; } = ToolPolicy ?? new();

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);

    public static async Task<AgentSettings> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var settings = JsonSerializer.Deserialize<AgentSettings>(json, ReadOptions) ?? new();
            return Migrate(settings, json);
        }
        catch (JsonException) { return new(); }
        catch (IOException) { return new(); }
        catch (UnauthorizedAccessException) { return new(); }
    }

    /// <summary>
    /// Applies forward migrations to a document read from disk. A file that predates the version field is
    /// treated as v1; each step brings the settings one version closer to <see cref="CurrentSchemaVersion"/>.
    /// </summary>
    private static AgentSettings Migrate(AgentSettings settings, string json)
    {
        var version = DetectVersion(settings, json);
        var current = settings;
        if (version < 2)
        {
            // v1 -> v2: the version field is now persisted, and a legacy empty model falls back to the default.
            current = current with { Model = string.IsNullOrWhiteSpace(current.Model) ? DefaultModel : current.Model };
        }

        return current with { SchemaVersion = CurrentSchemaVersion };
    }

    private static int DetectVersion(AgentSettings settings, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && (document.RootElement.TryGetProperty("schemaVersion", out _) || document.RootElement.TryGetProperty("SchemaVersion", out _)))
                return settings.SchemaVersion;
        }
        catch (JsonException) { }

        return 1;
    }

    public ToolPolicy CreateToolPolicy()
        => string.IsNullOrWhiteSpace(WorkingDirectory)
            ? ToolPolicy
            : ToolPolicy with { AllowedDirectories = [Path.GetFullPath(WorkingDirectory)] };

    public AgentSettings Validate() => Validate(out _);

    /// <summary>
    /// Same as <see cref="Validate()"/>, but reports why the stored endpoint was rejected instead of only
    /// substituting <see cref="OllamaAddress.Default"/>. Without that reason a mistyped address silently
    /// became "localhost" again on every start, which looked like the application ignoring its settings.
    /// </summary>
    /// <param name="endpointWarning">The rejection reason, or <c>null</c> when the endpoint was usable.</param>
    public AgentSettings Validate(out string? endpointWarning)
    {
        OllamaAddress.TryNormalize(OllamaEndpoint, out var endpoint, out endpointWarning);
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
