using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public sealed class OllamaClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public async Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("api/tags", cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Ollama returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}", null, response.StatusCode);
        }
        var result = await response.Content.ReadFromJsonAsync<ModelTagsResponse>(cancellationToken: cancellationToken);
        return result?.Models?.Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() ?? [];
    }

    public async Task<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        => (await ChatTurnAsync(model, messages, [], cancellationToken)).Content;

    public async Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest(model, messages.Select(ToOllamaMessage).ToArray(), true, tools.Count == 0 ? null : tools.ToArray());
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(request, options: RequestJsonOptions) };
        using var response = await httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Ollama returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}", null, response.StatusCode);
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var answer = new StringBuilder();
        var toolCalls = new Dictionary<string, ToolCallBuilder>();
        var completed = false;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                throw new InvalidDataException($"Ollama returned an error: {error.GetString()}");

            var chunk = document.Deserialize<ChatResponse>();
            if (chunk?.Message?.Content is { } content) answer.Append(content);
            if (chunk?.Message?.ToolCalls is { } calls)
            {
                foreach (var call in calls)
                {
                    var id = call.Id ?? call.Function?.Name ?? Guid.NewGuid().ToString("N");
                    if (!toolCalls.TryGetValue(id, out var builder)) toolCalls[id] = builder = new ToolCallBuilder(id);
                    builder.Name = call.Function?.Name ?? builder.Name;
                    if (call.Function is { } function)
                    {
                        builder.Arguments.Append(function.Arguments.ValueKind == JsonValueKind.String
                            ? function.Arguments.GetString()
                            : function.Arguments.GetRawText());
                    }
                }
            }
            if (chunk?.Done == true) { completed = true; break; }
        }
        if (!completed) throw new InvalidDataException("Ollama stream ended before completion");
        return new ChatTurn(answer.ToString(), toolCalls.Values.Select(x => new ChatToolCall(x.Id, x.Name, x.Arguments.ToString())).ToArray());
    }

    private static OllamaMessage ToOllamaMessage(ChatMessage message) => new(
        message.Role switch { MessageRole.User => "user", MessageRole.Tool => "tool", _ => "assistant" },
        message.Content,
        message.ToolName,
        message.ToolCalls?.Select(call => new OllamaToolCall(call.Id, new OllamaFunction(call.Name, ParseArguments(call.Arguments)))).ToArray());

    private static JsonElement ParseArguments(string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return document.RootElement.Clone();
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] OllamaMessage[] Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("tools")] ToolDefinition[]? Tools);
    private sealed record OllamaMessage([property: JsonPropertyName("role")] string Role, [property: JsonPropertyName("content")] string Content, [property: JsonPropertyName("tool_name")] string? ToolName = null, [property: JsonPropertyName("tool_calls")] OllamaToolCall[]? ToolCalls = null);
    private sealed record OllamaToolCall([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("function")] OllamaFunction? Function);
    private sealed record OllamaFunction([property: JsonPropertyName("name")] string? Name, [property: JsonPropertyName("arguments")] JsonElement Arguments);
    private sealed record ChatResponse([property: JsonPropertyName("message")] OllamaMessage? Message, [property: JsonPropertyName("done")] bool Done);
    private sealed record ModelTagsResponse([property: JsonPropertyName("models")] ModelInfo[]? Models);
    private sealed record ModelInfo([property: JsonPropertyName("name")] string Name);
    private sealed class ToolCallBuilder(string id)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = "";
        public StringBuilder Arguments { get; } = new();
    }
}
