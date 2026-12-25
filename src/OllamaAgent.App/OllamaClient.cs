using System.Net.Http.Json;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OllamaAgent.App.Infrastructure;

namespace OllamaAgent.App;

/// <param name="readIdleTimeout">Maximum gap between bytes of a response body; defaults to <see cref="Constants.HttpReadDataTimeout"/>.</param>
/// <param name="headersReadTimeout">Maximum time to wait for response headers; defaults to <see cref="Constants.HttpResponseHeadersReadTimeout"/>.</param>
public sealed partial class OllamaClient(HttpClient httpClient, IAppLogger? logger = null, TimeSpan? readIdleTimeout = null, TimeSpan? headersReadTimeout = null) : IOllamaClient
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaxAttempts = 3;
    private const int MaxErrorBodyCharacters = 4096;
    private readonly TimeSpan idleReadTimeout = readIdleTimeout ?? Constants.HttpReadDataTimeout;
    private readonly TimeSpan headersTimeout = headersReadTimeout ?? Constants.HttpResponseHeadersReadTimeout;

    public async Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var models = await SendWithRetryAsync(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "api/tags");
                using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                await using var stream = await ReadBodyStreamAsync(response.Content, cancellationToken);
                var result = await JsonSerializer.DeserializeAsync<ModelTagsResponse>(stream, ResponseJsonOptions, cancellationToken);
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

    public async Task<ModelDetails> GetModelInfoAsync(string model, CancellationToken cancellationToken = default)
    {
        try
        {
            var info = await SendWithRetryAsync(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/show")
                {
                    Content = JsonContent.Create(new ShowRequest(model), options: RequestJsonOptions)
                };
                using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                await using var stream = await ReadBodyStreamAsync(response.Content, cancellationToken);
                var result = await JsonSerializer.DeserializeAsync<ModelShowResponse>(stream, ResponseJsonOptions, cancellationToken);
                return ToModelDetails(model, result);
            }, cancellationToken);
            logger?.Info($"Loaded model info for {model}", "ollama");
            return info;
        }
        catch (Exception ex)
        {
            logger?.Error($"Failed to load model info for {model}", ex, "ollama");
            throw;
        }
    }

    public async Task<IReadOnlyList<RunningModel>> GetRunningModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var models = await SendWithRetryAsync(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "api/ps");
                using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                await using var stream = await ReadBodyStreamAsync(response.Content, cancellationToken);
                var result = await JsonSerializer.DeserializeAsync<RunningModelsResponse>(stream, ResponseJsonOptions, cancellationToken);
                return (IReadOnlyList<RunningModel>)(result?.Models?
                    .Where(model => !string.IsNullOrWhiteSpace(model.Name ?? model.Model))
                    .Select(model => new RunningModel(
                        model.Name ?? model.Model!,
                        model.Size,
                        model.SizeVram,
                        ParseTimestamp(model.ExpiresAt)))
                    .ToArray() ?? []);
            }, cancellationToken);
            logger?.Info($"Loaded {models.Count} running Ollama models", "ollama");
            return models;
        }
        catch (Exception ex)
        {
            logger?.Error("Failed to load running Ollama models", ex, "ollama");
            throw;
        }
    }

    /// <summary>Asks Ollama to release the model from memory immediately (<c>keep_alive: 0</c>).</summary>
    public async Task UnloadModelAsync(string model, CancellationToken cancellationToken = default)
    {
        try
        {
            await SendWithRetryAsync(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/generate")
                {
                    Content = JsonContent.Create(new UnloadRequest(model), options: RequestJsonOptions)
                };
                using var response = await SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                return true;
            }, cancellationToken);
            logger?.Info($"Unloaded Ollama model {model}", "ollama");
        }
        catch (Exception ex)
        {
            logger?.Error($"Failed to unload model {model}", ex, "ollama");
            throw;
        }
    }

    public async Task<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
        => (await ChatTurnAsync(model, messages, [], cancellationToken)).Content;

    public async Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null, GenerationOptions? options = null)
    {
        logger?.Info($"Chat request model={model} messages={messages.Count} tools={tools.Count}", "ollama");
        // A streaming answer cannot be replayed: once a token has reached the caller, retrying the request
        // would append a second copy to the same sink and duplicate the visible text. Retry only while the
        // attempt has emitted nothing yet, which still covers "server refused the request before streaming".
        var emittedContent = false;
        Action<string>? sink = onContent is null ? null : delta => { emittedContent = true; onContent(delta); };
        try
        {
            return await SendWithRetryAsync(async () =>
            {
                emittedContent = false;
                var request = new ChatRequest(
                    model,
                    messages.Select(ToOllamaMessage).ToArray(),
                    true,
                    tools.Count == 0 ? null : tools.ToArray(),
                    BuildOptions(options),
                    BuildKeepAlive(options?.KeepAlive));
                using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(request, options: RequestJsonOptions) };
                using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                await EnsureSuccessAsync(response, cancellationToken);
                await using var stream = await ReadBodyStreamAsync(response.Content, cancellationToken);
                return await OllamaStreamingParser.ParseAsync(stream, sink, cancellationToken);
            }, cancellationToken, () => !emittedContent);
        }
        catch (Exception ex)
        {
            logger?.Error($"Chat request failed model={model}", ex, "ollama");
            throw;
        }
    }

    /// <summary>
    /// Sends a request bounded by <see cref="Constants.HttpResponseHeadersReadTimeout"/>. Ollama can accept
    /// a connection and then go silent while loading a model, so waiting for headers gets its own limit
    /// instead of relying on the much larger overall <see cref="System.Net.Http.HttpClient.Timeout"/>.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken)
    {
        if (headersTimeout <= TimeSpan.Zero || headersTimeout == Timeout.InfiniteTimeSpan)
            return await httpClient.SendAsync(request, completionOption, cancellationToken);

        using var headersCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        headersCts.CancelAfter(headersTimeout);
        try
        {
            return await httpClient.SendAsync(request, completionOption, headersCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Ollama did not return response headers within {(int)headersTimeout.TotalSeconds} s.");
        }
    }

    /// <summary>
    /// Opens the response body with a per-read idle limit so a stalled stream fails fast instead of holding
    /// the request open for the whole <see cref="System.Net.Http.HttpClient.Timeout"/>.
    /// </summary>
    private async Task<Stream> ReadBodyStreamAsync(HttpContent content, CancellationToken cancellationToken)
        => IdleTimeoutStream.Wrap(await content.ReadAsStreamAsync(cancellationToken), idleReadTimeout);

    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await ReadLimitedAsStringAsync(response.Content, cancellationToken);
        throw new HttpRequestException($"Ollama returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}", null, response.StatusCode);
    }

    /// <summary>
    /// Reads at most <see cref="MaxErrorBodyCharacters"/> characters of an error body so a broken
    /// or hostile server cannot force an out-of-memory through an unbounded error response.
    /// </summary>
    private async Task<string> ReadLimitedAsStringAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await ReadBodyStreamAsync(content, cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: false);
        var builder = new StringBuilder();
        var buffer = new char[4096];
        while (builder.Length <= MaxErrorBodyCharacters)
        {
            var read = await reader.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            builder.Append(buffer, 0, read);
        }

        return builder.Length > MaxErrorBodyCharacters
            ? builder.ToString(0, MaxErrorBodyCharacters) + "…[truncated]"
            : builder.ToString();
    }

    private async Task<T> SendWithRetryAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken, Func<bool>? canRetry = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await operation(); }
            catch (HttpRequestException ex) when (attempt < MaxAttempts && IsTransient(ex) && !cancellationToken.IsCancellationRequested && (canRetry?.Invoke() ?? true))
            {
                logger?.Warning($"Retrying Ollama request after transient error (attempt {attempt}): {ex.StatusCode}", "ollama");
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken);
            }
        }
    }

    private static bool IsTransient(HttpRequestException exception)
        => exception.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            || (exception.StatusCode >= HttpStatusCode.InternalServerError && exception.StatusCode <= HttpStatusCode.HttpVersionNotSupported);
}
