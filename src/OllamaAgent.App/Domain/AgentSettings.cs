using System.Globalization;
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
    int SchemaVersion = AgentSettings.CurrentSchemaVersion,
    double? Temperature = null,
    double? TopP = null,
    int? NumContext = null,
    int? NumPredict = null,
    int? Seed = null,
    string SystemPrompt = "",
    string KeepAlive = "")
{
    /// <summary>Schema version written by the current build; older files are migrated on load.</summary>
    public const int CurrentSchemaVersion = 3;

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

        if (version < 3)
        {
            // v2 -> v3: generation options and the custom system prompt were introduced. A file written before
            // them keeps the "not configured" defaults, so only the string fields need normalizing.
            current = current with
            {
                SystemPrompt = NormalizeSystemPrompt(current.SystemPrompt),
                KeepAlive = NormalizeKeepAlive(current.KeepAlive)
            };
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
            ToolPolicy = ToolPolicy with { MaxOutputLength = Math.Clamp(ToolPolicy.MaxOutputLength, Constants.MinMaxOutputLength, Constants.MaxMaxOutputLength) },
            Temperature = Temperature is { } temperature ? Math.Clamp(temperature, Constants.MinTemperature, Constants.MaxTemperature) : null,
            TopP = TopP is { } topP ? Math.Clamp(topP, Constants.MinTopP, Constants.MaxTopP) : null,
            NumContext = NumContext is { } numContext ? Math.Clamp(numContext, Constants.MinNumContext, Constants.MaxNumContext) : null,
            NumPredict = NumPredict is { } numPredict ? NormalizeNumPredict(numPredict) : null,
            Seed = Seed is { } seed ? Math.Clamp(seed, Constants.MinSeed, int.MaxValue) : null,
            SystemPrompt = NormalizeSystemPrompt(SystemPrompt),
            KeepAlive = NormalizeKeepAlive(KeepAlive)
        };
    }

    /// <summary>Builds the request payload from the validated settings; null fields are omitted from JSON.</summary>
    public GenerationOptions CreateGenerationOptions() => new()
    {
        Temperature = Temperature,
        TopP = TopP,
        NumContext = NumContext,
        NumPredict = NumPredict,
        Seed = Seed,
        KeepAlive = string.IsNullOrWhiteSpace(KeepAlive) ? null : KeepAlive
    };

    private static int NormalizeNumPredict(int numPredict)
        => numPredict < 0 ? -1 : Math.Clamp(numPredict, Constants.MinNumPredict, Constants.MaxNumPredict);

    private static string NormalizeSystemPrompt(string? systemPrompt)
    {
        var trimmed = systemPrompt?.Trim() ?? "";
        return trimmed.Length <= Constants.MaxSystemPromptLength ? trimmed : trimmed[..Constants.MaxSystemPromptLength];
    }

    /// <summary>
    /// True when the value is empty, an integer number of seconds, or a Go-style duration ("30s", "5m", "1h").
    /// The settings dialog uses this to report a typo instead of silently dropping the value on save.
    /// </summary>
    public static bool IsValidKeepAlive(string? keepAlive)
    {
        var trimmed = keepAlive?.Trim() ?? "";
        if (trimmed.Length == 0) return true;
        return long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) || IsDuration(trimmed);
    }

    /// <summary>
    /// Accepts an integer number of seconds or a Go-style duration ("30s", "5m", "1h"). An empty or
    /// unrecognized value falls back to "not configured", which leaves Ollama's own default in place.
    /// </summary>
    private static string NormalizeKeepAlive(string? keepAlive)
        => IsValidKeepAlive(keepAlive) ? keepAlive?.Trim() ?? "" : "";

    private static bool IsDuration(string value)
    {
        var span = value.AsSpan();
        if (span.Length > 0 && span[0] == '-') span = span[1..];
        if (span.Length == 0) return false;

        var digits = 0;
        while (digits < span.Length && char.IsAsciiDigit(span[digits])) digits++;
        if (digits == 0) return false;

        var suffix = span[digits..];
        return suffix.Length == 0 || suffix is "ms" or "s" or "m" or "h";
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
