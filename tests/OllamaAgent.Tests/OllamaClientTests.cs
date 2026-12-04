using OllamaAgent.App;
using System.Net;
using System.Diagnostics;

namespace OllamaAgent.Tests;

public sealed class OllamaClientTests
{
    [Fact]
    public async Task OllamaClient_ReadsAllInstalledModels()
    {
        using var client = new HttpClient(new StubHandler("{\"models\":[{\"name\":\"llama3.2:latest\"},{\"name\":\"qwen2.5-coder:7b\"}] }")) { BaseAddress = new Uri("http://ollama/") };
        var models = await new OllamaClient(client).GetModelsAsync();
        Assert.Equal(["llama3.2:latest", "qwen2.5-coder:7b"], models);
    }

    [Fact]
    public async Task OllamaClient_ReadsStreamingChatResponseUntilDone()
    {
        const string stream = "{\"message\":{\"role\":\"assistant\",\"content\":\"part 1 \"},\"done\":false}\n{\"message\":{\"role\":\"assistant\",\"content\":\"part 2\"},\"done\":true}\n";
        using var client = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };
        var answer = await new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);
        Assert.Equal("part 1 part 2", answer);
    }

    [Theory]
    [InlineData("{\"error\":\"model unavailable\"}\n", "model unavailable")]
    [InlineData("{\"message\":{\"content\":\"partial\"},\"done\":false}\n", "completion")]
    public async Task OllamaClient_RejectsFailedOrIncompleteStream(string body, string expected)
    {
        using var http = new HttpClient(new StubHandler(body)) { BaseAddress = new Uri("http://ollama/") };

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new OllamaClient(http).ChatAsync("test", []));

        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OllamaClient_RejectsMalformedStreamingJson()
    {
        using var http = new HttpClient(new StubHandler("not-json\n")) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAnyAsync<Exception>(() => new OllamaClient(http).ChatAsync("test", []));
    }

    [Fact]
    public async Task OllamaClient_RejectsHttpFailureWithResponseBody()
    {
        using var http = new HttpClient(new StatusHandler(HttpStatusCode.NotFound, "model not found")) { BaseAddress = new Uri("http://ollama/") };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new OllamaClient(http).ChatAsync("test", []));

        Assert.Contains("model not found", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OllamaClient_RetriesTransientHttpFailures()
    {
        var handler = new RetryStatusHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        var answer = await new OllamaClient(http).ChatAsync("test", []);

        Assert.Equal("Recovered", answer);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task OllamaClient_DoesNotRetryStreamingAfterContentWasEmitted()
    {
        var handler = new FaultingStreamHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var deltas = new List<string>();

        await Assert.ThrowsAsync<HttpRequestException>(() => new OllamaClient(http).ChatTurnAsync("test", [], [], onContent: deltas.Add));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(["partial "], deltas);
    }

    [Fact]
    public async Task OllamaClient_StreamsContentDeltas()
    {
        const string stream = "{\"message\":{\"content\":\"a\"},\"done\":false}\n{\"message\":{\"content\":\"b\"},\"done\":true}\n";
        using var http = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };
        var deltas = new List<string>();

        var turn = await new OllamaClient(http).ChatTurnAsync("test", [], [], onContent: deltas.Add);

        Assert.Equal(["a", "b"], deltas);
        Assert.Equal("ab", turn.Content);
    }

    [Fact]
    public async Task OllamaClient_TimesOutWhenResponseHeadersNeverArrive()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(30))) { BaseAddress = new Uri("http://ollama/") };
        var client = new OllamaClient(http, headersReadTimeout: TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => client.GetModelsAsync());

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Waited {watch.ElapsedMilliseconds} ms for headers.");
    }

    [Fact]
    public async Task OllamaClient_TimesOutWhenStreamedBodyStopsProducingBytes()
    {
        using var http = new HttpClient(new StallBodyHandler()) { BaseAddress = new Uri("http://ollama/") };
        var client = new OllamaClient(http, readIdleTimeout: TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(async () => await client.ChatAsync("test", [new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now)]));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Waited {watch.ElapsedMilliseconds} ms for streamed bytes.");
    }
}
