using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

/// <summary>
/// Streaming parser for Ollama's <c>api/chat</c> endpoint.
/// Reads raw bytes and emits <see cref="ChatTurn"/> once the stream completes.
/// Handles multiple JSON objects on the same line and partial JSON fragments.
/// </summary>
public static class OllamaStreamingParser
{
    // Ollama emits one JSON chunk per generated token, so the number of chunks grows with the
    // answer length and must not be capped. The pending buffer is capped instead: it only holds
    // data that has not been parsed into a complete JSON object yet.
    private const int MaxPendingBufferCharacters = Constants.MaxPendingBufferCharacters;

    public static async Task<ChatTurn> ParseAsync(Stream stream, Action<string>? onContent = null, CancellationToken cancellationToken = default)
    {
        var answer = new StringBuilder();
        var toolCalls = new Dictionary<string, ToolCallBuilder>(StringComparer.Ordinal);
        var completed = false;
        int? promptEvalCount = null;
        int? evalCount = null;
        TimeSpan? evalDuration = null;

        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var buffer = new StringBuilder();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Drain the buffer into individual JSON objects.
            while (TryExtractNextJson(buffer, out var jsonLine))
            {
                if (string.IsNullOrWhiteSpace(jsonLine)) continue;

                using var document = JsonDocument.Parse(jsonLine);
                if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                    throw new InvalidDataException($"Ollama returned an error: {error.GetString()}");

                var chunk = document.Deserialize<ChatResponse>();
                if (chunk?.Message?.Content is { Length: > 0 } content)
                {
                    answer.Append(content);
                    onContent?.Invoke(content);
                }

                if (chunk?.Message?.ToolCalls is { } calls)
                    foreach (var call in calls)
                    {
                        var id = call.Id ?? call.Function?.Name ?? Guid.NewGuid().ToString("N");
                        if (!toolCalls.TryGetValue(id, out var builder)) toolCalls[id] = builder = new ToolCallBuilder(id);
                        builder.Name = call.Function?.Name ?? builder.Name;
                        if (call.Function is { } function)
                            builder.Arguments.Append(function.Arguments.ValueKind == JsonValueKind.String
                                ? function.Arguments.GetString() ?? string.Empty
                                : function.Arguments.GetRawText());
                    }

                if (chunk is not null)
                {
                    promptEvalCount = chunk.PromptEvalCount ?? promptEvalCount;
                    evalCount = chunk.EvalCount ?? evalCount;
                    if (chunk.EvalDuration is { } nanoseconds)
                        evalDuration = TimeSpan.FromTicks(Math.Max(0, nanoseconds) / 100);
                }

                if (chunk?.Done == true)
                {
                    completed = true;
                    break;
                }
            }

            if (completed) break;

            if (buffer.Length > MaxPendingBufferCharacters)
            {
                throw new InvalidDataException(
                    "Ollama streaming buffer exceeded " +
                    $"{MaxPendingBufferCharacters:N0} characters without a complete JSON object.");
            }

            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null) break;
            buffer.AppendLine(line);
        }

        if (!completed)
            throw new InvalidDataException("Ollama stream ended before completion");

        return new ChatTurn(
            answer.ToString(),
            toolCalls.Values.Select(x => new ChatToolCall(x.Id, x.Name, x.Arguments.ToString())).ToArray(),
            promptEvalCount,
            evalCount,
            evalDuration);
    }

    /// <summary>
    /// Extracts the next complete JSON object from the buffer.
    /// Handles nested braces, strings with escaped characters, and multiple JSON objects per line.
    /// </summary>
    private static bool TryExtractNextJson(StringBuilder buffer, out string json)
    {
        json = null!;
        var text = buffer.ToString();
        var depth = 0;
        var inString = false;
        var escaped = false;
        var start = -1;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];

            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\' && inString)
            {
                escaped = true;
                continue;
            }

            if (ch == '"')
            {
                inString = !inString;
                continue;
            }

            if (inString) continue;

            if (ch == '{')
            {
                if (depth == 0) start = i;
                depth++;
                continue;
            }

            if (ch == '}')
            {
                depth--;
                if (depth == 0 && start >= 0)
                {
                    json = text[start..(i + 1)];
                    buffer.Clear();
                    buffer.Append(text[(i + 1)..]);
                    return true;
                }
                if (depth < 0)
                {
                    buffer.Clear();
                    buffer.Append(text[(i + 1)..]);
                    return false;
                }
            }
        }

        return false;
    }

    private sealed record ChatResponse(
        [property: JsonPropertyName("message")] OllamaMessage? Message,
        [property: JsonPropertyName("done")] bool Done,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount = null,
        [property: JsonPropertyName("eval_count")] int? EvalCount = null,
        [property: JsonPropertyName("eval_duration")] long? EvalDuration = null);

    private sealed record OllamaMessage(
        [property: JsonPropertyName("content")] string? Content,
        [property: JsonPropertyName("tool_calls")] OllamaToolCall[]? ToolCalls);

    private sealed record OllamaToolCall(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("function")] OllamaFunction? Function);

    private sealed record OllamaFunction(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("arguments")] JsonElement Arguments);

    private sealed class ToolCallBuilder(string id)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = "";
        public StringBuilder Arguments { get; } = new();
    }
}
