using OllamaAgent.App;
using System.Net;
using System.Text;

namespace OllamaAgent.Tests;


internal sealed class RecordingApproval(bool approved) : IToolApproval
{
    public string? ToolName { get; private set; }

    public Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        ToolName = toolName;
        return Task.FromResult(approved);
    }
}

internal sealed class QueueHandler(Queue<string> responses) : HttpMessageHandler
{
    public List<string> RequestBodies { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsyncCore(request);

    private async Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request)
    {
        RequestBodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(responses.Dequeue()) };
    }
}

/// <summary>A readable stream whose reads wait far longer than any timeout used in these tests.</summary>
internal sealed class StallStream : MemoryStream
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => new(StallAsync(cancellationToken));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private static async Task<int> StallAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        return 0;
    }
}

internal sealed class QueueApproval(params ToolApprovalDecision[] decisions) : IToolApprovalPrompt
{
    private int _index;
    public int Calls { get; private set; }

    public Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(decisions[Math.Min(_index++, decisions.Length - 1)]);
    }
}

internal sealed class FakeOllamaClient(string answer, ChatTurn? turn = null) : IOllamaClient
{
    public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }
    public GenerationOptions? LastOptions { get; private set; }
    public IReadOnlyList<string> Models { get; init; } = [];
    public ModelDetails? Details { get; init; }
    public IReadOnlyList<RunningModel> RunningModels { get; init; } = [];
    public List<string> UnloadedModels { get; } = [];

    public Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Models);

    public Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null, GenerationOptions? options = null)
    {
        LastMessages = messages;
        LastOptions = options;
        onContent?.Invoke(answer);
        return Task.FromResult(turn ?? new ChatTurn(answer, []));
    }

    public Task<ModelDetails> GetModelInfoAsync(string model, CancellationToken cancellationToken = default)
        => Task.FromResult(Details ?? new ModelDetails(model, null, null, null, null, []));

    public Task<IReadOnlyList<RunningModel>> GetRunningModelsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(RunningModels);

    public Task UnloadModelAsync(string model, CancellationToken cancellationToken = default)
    {
        UnloadedModels.Add(model);
        return Task.CompletedTask;
    }
}

internal sealed class RecordingPlanApproval(bool approved) : IPlanApproval
{
    public AgentPlan? Plan { get; private set; }

    public Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken)
    {
        Plan = plan;
        return Task.FromResult(approved);
    }
}

/// <summary>Serves 200 OK with a body that accepts a read and then never returns any byte.</summary>
internal sealed class StallBodyHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallStream()) });
}

internal sealed class StubHandler(string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
}

internal sealed class CapturingHandler(string responseBody = "{\"message\":{\"content\":\"ok\"},\"done\":true}\n") : HttpMessageHandler
{
    public string? RequestBody { get; private set; }
    public HttpMethod? LastMethod { get; private set; }
    public Uri? LastUri { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastMethod = request.Method;
        LastUri = request.RequestUri;
        RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(responseBody) };
    }
}

internal sealed class RecordingHttpClientProvider(HttpMessageHandler? handler = null) : IHttpClientProvider
{
    public Uri? BaseAddress { get; private set; }
    public TimeSpan? Timeout { get; private set; }
    public HttpClient? LastClient { get; private set; }

    public HttpClient CreateClient(Uri? baseAddress = null, TimeSpan? timeout = null)
    {
        BaseAddress = baseAddress;
        Timeout = timeout;
        LastClient = new HttpClient(handler ?? new StubHandler("{}"))
        {
            BaseAddress = baseAddress,
            Timeout = timeout ?? System.Threading.Timeout.InfiniteTimeSpan
        };
        return LastClient;
    }
}

internal sealed class RejectingSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => throw new InvalidOperationException("Continuation captured the UI context.");
}

internal sealed class DelayedHandler(TimeSpan delay, string body = "{\"RelatedTopics\":[]}") : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(delay, cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}

internal sealed class RetryStatusHandler : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("temporary") }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"Recovered\"},\"done\":true}\n") });
    }
}

internal sealed class StatusHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
}

/// <summary>Serves one partial stream on the first call and a full answer afterwards, so a retry would be visible.</summary>
internal sealed class FaultingStreamHandler : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        Stream body = Calls == 1
            ? new FaultingStream("{\"message\":{\"content\":\"partial \"},\"done\":false}\n")
            : new MemoryStream(Encoding.UTF8.GetBytes("{\"message\":{\"content\":\"recovered\"},\"done\":true}\n"));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
    }
}

/// <summary>A readable stream that serves one buffered chunk and then fails the next read with a transient transport error.</summary>
internal sealed class FaultingStream(string firstChunk) : Stream
{
    private byte[]? _pending = Encoding.UTF8.GetBytes(firstChunk);

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_pending is { } pending)
        {
            var take = Math.Min(pending.Length, count);
            Array.Copy(pending, 0, buffer, offset, take);
            _pending = take < pending.Length ? pending[take..] : null;
            return take;
        }

        throw new HttpRequestException("stream broke mid-body", null, HttpStatusCode.ServiceUnavailable);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var scratch = new byte[buffer.Length];
        var read = Read(scratch, 0, scratch.Length);
        scratch.AsSpan(0, read).CopyTo(buffer.Span);
        return ValueTask.FromResult(read);
    }
}
