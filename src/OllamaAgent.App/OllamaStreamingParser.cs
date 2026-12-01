using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public static class OllamaStreamingParser
{
    public static async Task<ChatTurn> ParseAsync(Stream stream, Action<string>? onContent = null, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        var answer = new StringBuilder();
        var toolCalls = new Dictionary<string, ToolCallBuilder>();
        var completed = false;
        int? promptEvalCount = null;
        int? evalCount = null;
        TimeSpan? evalDuration = null;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var document = JsonDocument.Parse(line);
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
                        builder.Arguments.Append(function.Arguments.ValueKind == JsonValueKind.String ? function.Arguments.GetString() : function.Arguments.GetRawText());
                }

            if (chunk is not null)
            {
                promptEvalCount = chunk.PromptEvalCount ?? promptEvalCount;
                evalCount = chunk.EvalCount ?? evalCount;
                if (chunk.EvalDuration is { } nanoseconds)
                    evalDuration = TimeSpan.FromTicks(Math.Max(0, nanoseconds) / 100);
            }

            if (chunk?.Done == true) { completed = true; break; }
        }
        if (!completed) throw new InvalidDataException("Ollama stream ended before completion");
        return new ChatTurn(
            answer.ToString(),
            toolCalls.Values.Select(x => new ChatToolCall(x.Id, x.Name, x.Arguments.ToString())).ToArray(),
            promptEvalCount,
            evalCount,
            evalDuration);
    }

    private sealed record ChatResponse(
        [property: JsonPropertyName("message")] OllamaMessage? Message,
        [property: JsonPropertyName("done")] bool Done,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount = null,
        [property: JsonPropertyName("eval_count")] int? EvalCount = null,
        [property: JsonPropertyName("eval_duration")] long? EvalDuration = null);
    private sealed record OllamaMessage([property: JsonPropertyName("content")] string? Content, [property: JsonPropertyName("tool_calls")] OllamaToolCall[]? ToolCalls);
    private sealed record OllamaToolCall([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("function")] OllamaFunction? Function);
    private sealed record OllamaFunction([property: JsonPropertyName("name")] string? Name, [property: JsonPropertyName("arguments")] JsonElement Arguments);
    private sealed class ToolCallBuilder(string id)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = "";
        public StringBuilder Arguments { get; } = new();
    }
}
