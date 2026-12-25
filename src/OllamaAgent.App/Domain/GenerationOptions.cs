namespace OllamaAgent.App;

/// <summary>
/// Sampling parameters and model retention sent to Ollama with a chat request. A null value means
/// "not configured": the field is omitted from the JSON so the model's own default applies.
/// </summary>
public sealed record GenerationOptions
{
    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public int? NumContext { get; init; }
    public int? NumPredict { get; init; }
    public int? Seed { get; init; }

    /// <summary>How long the model stays loaded after the request: "0" unloads it, "-1" keeps it forever.</summary>
    public string? KeepAlive { get; init; }

    public bool IsEmpty => Temperature is null && TopP is null && NumContext is null && NumPredict is null
        && Seed is null && string.IsNullOrWhiteSpace(KeepAlive);
}
