using System.Net.Http.Json;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public sealed class OllamaClient(HttpClient httpClient, IAppLogger? logger = null) : IOllamaClient
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const int MaxAttempts = 3;

    public async Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var models = await SendWithRetryAsync(async () =>
            {
                using var response = await httpClient.GetAsync("api/tags", cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                var result = await response.Content.ReadFromJsonAsync<ModelTagsResponse>(cancellationToken: cancellationToken);
                return (IReadOnlyList<string>)(result?.Models?.Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() ?? []);
            }, cancellationToken);
            logger?.Info($"Loaded {models.Count} Ollama models", "ollama");
            return models;
        }
        catch (Exception ex)
        {
            logger?.Error("Failed to load Ollama models", ex, "ollama");
            throw;
        }
    }

    public async Task<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        => (await ChatTurnAsync(model, messages, [], cancellationToken)).Content;

    public async Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null)
    {
        logger?.Info($"Chat request model={model} messages={messages.Count} tools={tools.Count}", "ollama");
        try
        {
            return await SendWithRetryAsync(async () =>
            {
                var request = new ChatRequest(model, messages.Select(ToOllamaMessage).ToArray(), true, tools.Count == 0 ? null : tools.ToArray());
                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(request, options: RequestJsonOptions) };
                using var response = await httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await OllamaStreamingParser.ParseAsync(stream, onContent, cancellationToken);
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger?.Error($"Chat request failed model={model}", ex, "ollama");
            throw;
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException($"Ollama returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}", null, response.StatusCode);
    }

    private async Task<T> SendWithRetryAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await operation(); }
            catch (HttpRequestException ex) when (attempt < MaxAttempts && IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                logger?.Warning($"Retrying Ollama request after transient error (attempt {attempt}): {ex.StatusCode}", "ollama");
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken);
            }
        }
    }

    private static bool IsTransient(HttpRequestException exception)
        => exception.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            || (exception.StatusCode >= HttpStatusCode.InternalServerError && exception.StatusCode <= HttpStatusCode.HttpVersionNotSupported);

    private static OllamaMessage ToOllamaMessage(ChatMessage message) => new(
        message.Role switch { MessageRole.User => "user", MessageRole.Tool => "tool", MessageRole.System => "system", _ => "assistant" },
        message.Content,
        message.ToolName,
        message.ToolCalls?.Select(call => new OllamaToolCall(call.Id, new OllamaFunction(call.Name, ParseArguments(call.Arguments)))).ToArray());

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
        [property: JsonPropertyName("tools")] ToolDefinition[]? Tools);
    private sealed record OllamaMessage([property: JsonPropertyName("role")] string Role, [property: JsonPropertyName("content")] string Content, [property: JsonPropertyName("tool_name")] string? ToolName = null, [property: JsonPropertyName("tool_calls")] OllamaToolCall[]? ToolCalls = null);
    private sealed record OllamaToolCall([property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("function")] OllamaFunction? Function);
    private sealed record OllamaFunction([property: JsonPropertyName("name")] string? Name, [property: JsonPropertyName("arguments")] JsonElement Arguments);
    private sealed record ModelTagsResponse([property: JsonPropertyName("models")] ModelInfo[]? Models);
    private sealed record ModelInfo([property: JsonPropertyName("name")] string Name);
}
