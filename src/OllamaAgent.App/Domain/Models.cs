using System.Text.Json;

namespace OllamaAgent.App;

public enum MessageRole { User, Assistant, Tool, System }

public sealed record ChatMessage(
    MessageRole Role,
    string Content,
    DateTimeOffset CreatedAt,
    string? ToolName = null,
    IReadOnlyList<ChatToolCall>? ToolCalls = null,
    string? ToolCallId = null,
    IReadOnlyList<string>? Images = null,
    IReadOnlyList<ChatAttachment>? Attachments = null);
public sealed record ToolResult(bool Success, string Output);
public sealed record ChatToolCall(string Id, string Name, string Arguments);

/// <summary>A text file attached to a message; inlined into the request with a marker.</summary>
public sealed record ChatAttachment(string Name, string MimeType, string Content);
public sealed record ChatTurn(string Content, IReadOnlyList<ChatToolCall> ToolCalls, int? PromptEvalCount = null, int? EvalCount = null, TimeSpan? EvalDuration = null);
public sealed record AgentMetrics(int PromptTokens, int CompletionTokens, TimeSpan? Duration);

/// <summary>Summary of an installed model returned by <c>/api/show</c>.</summary>
public sealed record ModelDetails(
    string Name,
    int? ContextLength,
    string? Quantization,
    string? ParameterSize,
    string? Family,
    IReadOnlyList<string> Capabilities)
{
    public bool SupportsVision => Capabilities.Contains("vision", StringComparer.OrdinalIgnoreCase);
    public bool SupportsTools => Capabilities.Contains("tools", StringComparer.OrdinalIgnoreCase);
}

/// <summary>A model currently loaded in Ollama memory, as reported by <c>/api/ps</c>.</summary>
public sealed record RunningModel(string Name, long SizeBytes, long SizeVramBytes, DateTimeOffset? ExpiresAt);
public enum ToolExecutionStatus { Started, AwaitingApproval, Completed, Failed, Cancelled }
public sealed record ToolExecutionEvent(string CallId, string Name, string Arguments, ToolExecutionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt = null, string? Output = null, string? Error = null)
{
    public TimeSpan? Duration => FinishedAt is { } finished ? finished - StartedAt : null;
}

public static class ToolArgumentParser
{
    /// <summary>
    /// Extracts the effective argument string from a model-supplied tool arguments payload.
    /// </summary>
    /// <remarks>
    /// A JSON string payload is unwrapped to its string value; any other payload is passed through
    /// unchanged so the tool can read typed properties (e.g., <c>{path, content}</c>) from it.
    /// </remarks>
    public static bool TryGetArgument(string arguments, out string argument, out string? error)
    {
        argument = arguments;
        error = null;
        if (string.IsNullOrWhiteSpace(arguments))
        {
            argument = "";
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            if (document.RootElement.ValueKind == JsonValueKind.String)
                argument = document.RootElement.GetString() ?? "";

            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid tool arguments: {ex.Message}";
            return false;
        }
    }

    public static string GetDisplayArgument(string arguments)
        => TryGetArgument(arguments, out var argument, out _) ? argument : arguments;

    /// <summary>Extracts two string properties, e.g. {path, content}. Blank values count as present.</summary>
    public static bool TryGetJsonStringProperties(string value, out string path, out string content, string pathProperty, string contentProperty)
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

    /// <summary>Extracts one trimmed, non-empty string property. Empty values are reported as missing.</summary>
    public static bool TryGetJsonStringProperty(string value, out string path, string pathProperty)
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

    /// <summary>Peeks at a single string property, ignoring arguments that are not a JSON object.</summary>
    public static string? TryGetJsonProperty(string value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimStart()[0] != '{') return null;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException) { return null; }
    }
}
