using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

/// <summary>
/// Request/response mapping of <see cref="OllamaClient"/>: builds the Ollama message shapes from domain
/// records and parses the server payloads. Kept in a partial file because the client is already close to
/// the source-file line limit.
/// </summary>
public sealed partial class OllamaClient
{
    private static ModelDetails ToModelDetails(string model, ModelShowResponse? result)
    {
        var capabilities = result?.Capabilities?.Where(capability => !string.IsNullOrWhiteSpace(capability)).ToArray() ?? [];
        return new ModelDetails(
            model,
            ExtractContextLength(result),
            NullIfBlank(result?.Details?.QuantizationLevel),
            NullIfBlank(result?.Details?.ParameterSize),
            NullIfBlank(result?.Details?.Family),
            capabilities);
    }

    private static int? ExtractContextLength(ModelShowResponse? result)
    {
        if (result?.ModelInfo is { } info)
        {
            foreach (var (key, value) in info)
            {
                if (key.EndsWith(".context_length", StringComparison.OrdinalIgnoreCase)
                    && value.ValueKind == JsonValueKind.Number
                    && value.TryGetInt32(out var length)
                    && length > 0)
                    return length;
            }
        }

        return ParseNumCtx(result?.Parameters);
    }

    private static int? ParseNumCtx(string? parameters)
    {
        if (string.IsNullOrWhiteSpace(parameters)) return null;
        foreach (var line in parameters.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2
                && string.Equals(parts[0], "num_ctx", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length)
                && length > 0)
                return length;
        }

        return null;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTimeOffset? ParseTimestamp(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp)
            ? timestamp
            : null;

    private static Dictionary<string, object>? BuildOptions(GenerationOptions? options)
    {
        if (options is null) return null;
        var values = new Dictionary<string, object>();
        if (options.Temperature is { } temperature) values["temperature"] = temperature;
        if (options.TopP is { } topP) values["top_p"] = topP;
        if (options.NumContext is { } numContext) values["num_ctx"] = numContext;
        if (options.NumPredict is { } numPredict) values["num_predict"] = numPredict;
        if (options.Seed is { } seed) values["seed"] = seed;
        return values.Count == 0 ? null : values;
    }

    /// <summary>
    /// Ollama accepts keep_alive either as a number of seconds or as a Go duration string. Numeric values
    /// are sent as JSON numbers so "0" and "-1" keep their special meaning instead of being parsed as
    /// durations (Go rejects "-1" without a unit).
    /// </summary>
    private static object? BuildKeepAlive(string? keepAlive)
    {
        var trimmed = keepAlive?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ? seconds : trimmed;
    }

    private static OllamaMessage ToOllamaMessage(ChatMessage message) => new(
        message.Role switch { MessageRole.User => "user", MessageRole.Tool => "tool", MessageRole.System => "system", _ => "assistant" },
        BuildContent(message),
        message.ToolName,
        message.ToolCalls?.Select(call => new OllamaToolCall(call.Id, new OllamaFunction(call.Name, ParseArguments(call.Arguments)))).ToArray(),
        ValidateImages(message.Images));

    /// <summary>
    /// Inlines text attachments into the message content, each wrapped in a marker block so the model can
    /// tell the attachment apart from the user's own words. The bounds reject a request that would push the
    /// context window past what the model can read.
    /// </summary>
    private static string BuildContent(ChatMessage message)
    {
        if (message.Attachments is not { Count: > 0 }) return message.Content;
        if (message.Attachments.Count > Constants.MaxAttachmentsPerMessage)
            throw new ArgumentException($"Too many attachments in one message: {message.Attachments.Count} (limit {Constants.MaxAttachmentsPerMessage}).");

        var builder = new StringBuilder(message.Content);
        var total = 0;
        foreach (var attachment in message.Attachments)
        {
            var content = attachment.Content ?? "";
            var size = Encoding.UTF8.GetByteCount(content);
            if (size > Constants.MaxAttachmentBytes)
                throw new ArgumentException($"Attachment '{attachment.Name}' is too large: {size} bytes (limit {Constants.MaxAttachmentBytes}).");
            total += size;
            if (total > Constants.MaxAttachmentTotalBytes)
                throw new ArgumentException($"Attachments are too large: {total} bytes total (limit {Constants.MaxAttachmentTotalBytes}).");

            builder.Append('\n')
                .AppendLine($"<attachment name=\"{EscapeAttribute(attachment.Name)}\" type=\"{EscapeAttribute(attachment.MimeType)}\">")
                .AppendLine(content)
                .AppendLine("</attachment>");
        }

        return builder.ToString();
    }

    /// <summary>Keeps the marker structure intact when a file name contains quotes or line breaks.</summary>
    private static string EscapeAttribute(string value)
        => value.Replace("\"", "'").Replace('\r', ' ').Replace('\n', ' ');

    private static string[]? ValidateImages(IReadOnlyList<string>? images)
    {
        if (images is not { Count: > 0 }) return null;
        if (images.Count > Constants.MaxImagesPerMessage)
            throw new ArgumentException($"Too many images in one message: {images.Count} (limit {Constants.MaxImagesPerMessage}).");

        var total = 0;
        foreach (var image in images)
        {
            // Base64 expands by about 3/4; the decoded size is what Ollama has to hold in memory.
            var bytes = image.Length * 3 / 4;
            if (bytes > Constants.MaxImageBytes)
                throw new ArgumentException($"Image is too large: {bytes} bytes (limit {Constants.MaxImageBytes}).");
            total += bytes;
        }

        if (total > Constants.MaxImagesTotalBytes)
            throw new ArgumentException($"Images are too large: {total} bytes total (limit {Constants.MaxImagesTotalBytes}).");

        return images.ToArray();
    }

    private static JsonElement ParseArguments(string arguments)
    {
        try
        {
            using var document = JsonDocument.Parse(arguments);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var fallback = JsonDocument.Parse("{}");
            return fallback.RootElement.Clone();
        }
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] OllamaMessage[] Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("tools")] ToolDefinition[]? Tools,
        [property: JsonPropertyName("options")] Dictionary<string, object>? Options = null,
        [property: JsonPropertyName("keep_alive")] object? KeepAlive = null);
    private sealed record OllamaMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("tool_name")] string? ToolName = null,
        [property: JsonPropertyName("tool_calls")] OllamaToolCall[]? ToolCalls = null,
        [property: JsonPropertyName("images")] string[]? Images = null);
    private sealed record OllamaToolCall([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("function")] OllamaFunction? Function);
    private sealed record OllamaFunction([property: JsonPropertyName("name")] string? Name, [property: JsonPropertyName("arguments")] JsonElement Arguments);
    private sealed record ModelTagsResponse([property: JsonPropertyName("models")] ModelInfo[]? Models);
    private sealed record ModelInfo([property: JsonPropertyName("name")] string Name);
    private sealed record ShowRequest([property: JsonPropertyName("model")] string Model);
    private sealed record UnloadRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("keep_alive")] int KeepAlive = 0);
    private sealed record ModelShowResponse(
        [property: JsonPropertyName("parameters")] string? Parameters,
        [property: JsonPropertyName("capabilities")] string[]? Capabilities,
        [property: JsonPropertyName("details")] ModelShowDetails? Details,
        [property: JsonPropertyName("model_info")] Dictionary<string, JsonElement>? ModelInfo);
    private sealed record ModelShowDetails(
        [property: JsonPropertyName("parameter_size")] string? ParameterSize,
        [property: JsonPropertyName("quantization_level")] string? QuantizationLevel,
        [property: JsonPropertyName("family")] string? Family);
    private sealed record RunningModelsResponse([property: JsonPropertyName("models")] RunningModelResponse[]? Models);
    private sealed record RunningModelResponse(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("size_vram")] long SizeVram,
        [property: JsonPropertyName("expires_at")] string? ExpiresAt);
}
