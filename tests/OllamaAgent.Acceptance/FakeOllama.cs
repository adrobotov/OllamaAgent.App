using System.Net;
using System.Text;
using OllamaAgent.App;

namespace OllamaAgent.Acceptance;

/// <summary>
/// In-process HTTP handler that responds to the Ollama REST endpoints (<c>api/tags</c> and <c>api/chat</c>)
/// with deterministic NDJSON. The acceptance suite injects this through <see cref="FakeHttpClientProvider"/>
/// so tests verify real streaming, tool execution and cancellation paths without an external server.
/// </summary>
internal sealed class FakeOllamaHandler : HttpMessageHandler
{
    private readonly Queue<string> _chatResponses = new();
    private readonly List<string> _requestBodies = [];

    public IReadOnlyList<string> RequestBodies => _requestBodies;

    /// <summary>Enqueues one NDJSON response for the next chat request.</summary>

    /// <summary>Enqueues one NDJSON response for the next chat request.</summary>
    public void EnqueueChatResponse(string ndjson) => _chatResponses.Enqueue(ndjson);

    /// <summary>Removes any queued fallback response so each test controls its own request sequence.</summary>
    public void Clear()
    {
        lock (_chatResponses) _chatResponses.Clear();
        lock (_requestBodies) _requestBodies.Clear();
    }

    /// <summary>Enqueues a streaming response that emits tokens one by one with a delay.</summary>
    public void EnqueueStreamingResponse(string[] tokens, bool done = true)
    {
        var builder = new StringBuilder();
        foreach (var token in tokens)
            builder.Append("{\"message\":{\"content\":\"").Append(Escape(token)).Append("\"},\"done\":false}\n");
        if (done)
            builder.Append("{\"message\":{\"content\":\"\"},\"done\":true,\"eval_count\":10,\"prompt_eval_count\":3}\n");
        _chatResponses.Enqueue(builder.ToString());
    }

    /// <summary>Enqueues a response that asks for a tool call.</summary>
    public void EnqueueToolCallResponse(string callId, string toolName, string arguments)
    {
        var json = $"{{\"message\":{{\"tool_calls\":[{{\"id\":\"{callId}\",\"function\":{{\"name\":\"{toolName}\",\"arguments\":{arguments}}}}}]}},\"done\":true}}\n";
        _chatResponses.Enqueue(json);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";

        if (path.Contains("api/tags"))
            return Ok("{\"models\":[{\"name\":\"llama3.2\"},{\"name\":\"mistral\"}]}");

        if (path.Contains("api/chat"))
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : "";
            lock (_requestBodies) _requestBodies.Add(body);

            string responseText;
            lock (_chatResponses)
                responseText = _chatResponses.Count > 0 ? _chatResponses.Dequeue()
                    : "{\"message\":{\"content\":\"fallback\"},\"done\":true}\n";

            return Ok(responseText);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Ok(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/x-ndjson") };

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
}

/// <summary>
/// Returns <see cref="HttpClient"/> instances backed by <see cref="FakeOllamaHandler"/>,
/// replacing real network calls during acceptance tests.
/// </summary>
internal sealed class FakeHttpClientProvider(FakeOllamaHandler handler) : IHttpClientProvider
{
    public HttpClient CreateClient(Uri? baseAddress = null, TimeSpan? timeout = null)
    {
        var client = new HttpClient(handler);
        if (baseAddress is not null) client.BaseAddress = baseAddress;
        if (timeout is not null) client.Timeout = timeout.Value;
        return client;
    }
}
