using OllamaAgent.App;
using System.Net;
using System.Diagnostics;
using System.Text.Json;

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
    public async Task OllamaClient_GetModelInfoParsesContextCapabilitiesAndQuantization()
    {
        const string body = "{\"parameters\":\"num_ctx 4096\",\"capabilities\":[\"completion\",\"tools\",\"vision\"],\"details\":{\"parameter_size\":\"8.0B\",\"quantization_level\":\"Q4_K_M\",\"family\":\"llama\"},\"model_info\":{\"llama.context_length\":8192}}";
        var handler = new CapturingHandler(body);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        var info = await new OllamaClient(http).GetModelInfoAsync("llama3.2");

        Assert.Equal("llama3.2", info.Name);
        Assert.Equal(8192, info.ContextLength);
        Assert.Equal("Q4_K_M", info.Quantization);
        Assert.Equal("8.0B", info.ParameterSize);
        Assert.Equal("llama", info.Family);
        Assert.True(info.SupportsVision);
        Assert.True(info.SupportsTools);
        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal("http://ollama/api/show", handler.LastUri!.ToString());
        using var request = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("llama3.2", request.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task OllamaClient_GetModelInfoFallsBackToNumCtxParameter()
    {
        const string body = "{\"parameters\":\"num_ctx 2048\",\"capabilities\":[]}";
        using var http = new HttpClient(new StubHandler(body)) { BaseAddress = new Uri("http://ollama/") };

        var info = await new OllamaClient(http).GetModelInfoAsync("llama3.2");

        Assert.Equal(2048, info.ContextLength);
        Assert.Null(info.Quantization);
        Assert.False(info.SupportsVision);
    }

    [Fact]
    public async Task OllamaClient_GetRunningModelsParsesSizeAndExpiry()
    {
        const string body = "{\"models\":[{\"name\":\"llama3.2:latest\",\"size\":123456,\"size_vram\":65536,\"expires_at\":\"2026-01-01T12:00:00Z\"}]}";
        var handler = new CapturingHandler(body);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        var models = await new OllamaClient(http).GetRunningModelsAsync();

        var model = Assert.Single(models);
        Assert.Equal("llama3.2:latest", model.Name);
        Assert.Equal(123456, model.SizeBytes);
        Assert.Equal(65536, model.SizeVramBytes);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), model.ExpiresAt);
        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal("http://ollama/api/ps", handler.LastUri!.ToString());
    }

    [Fact]
    public async Task OllamaClient_UnloadModelSendsKeepAliveZero()
    {
        var handler = new CapturingHandler("{}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new OllamaClient(http).UnloadModelAsync("llama3.2");

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal("http://ollama/api/generate", handler.LastUri!.ToString());
        using var request = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("llama3.2", request.RootElement.GetProperty("model").GetString());
        Assert.Equal(0, request.RootElement.GetProperty("keep_alive").GetInt32());
    }

    [Fact]
    public async Task OllamaClient_SendsImagesInTheChatMessage()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var message = new ChatMessage(MessageRole.User, "look at this", DateTimeOffset.Now, Images: ["aGVsbG8="]);

        await new OllamaClient(http).ChatAsync("test", [message]);

        using var document = JsonDocument.Parse(handler.RequestBody!);
        var sent = document.RootElement.GetProperty("messages")[0];
        Assert.Equal("look at this", sent.GetProperty("content").GetString());
        Assert.Equal("aGVsbG8=", sent.GetProperty("images")[0].GetString());
    }

    [Fact]
    public async Task OllamaClient_InlinesAttachmentsWithMarker()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var message = new ChatMessage(MessageRole.User, "see the file", DateTimeOffset.Now,
            Attachments: [new ChatAttachment("notes.txt", "text/plain", "hello attachment")]);

        await new OllamaClient(http).ChatAsync("test", [message]);

        using var document = JsonDocument.Parse(handler.RequestBody!);
        var content = document.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("see the file", content);
        Assert.Contains("<attachment name=\"notes.txt\" type=\"text/plain\">", content);
        Assert.Contains("hello attachment", content);
        Assert.Contains("</attachment>", content);
    }

    [Fact]
    public async Task OllamaClient_RejectsTooManyImages()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var images = Enumerable.Repeat("aGVsbG8=", Constants.MaxImagesPerMessage + 1).ToArray();
        var message = new ChatMessage(MessageRole.User, "too many", DateTimeOffset.Now, Images: images);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => new OllamaClient(http).ChatAsync("test", [message]));

        Assert.Contains("Too many images", error.Message);
    }

    [Fact]
    public async Task OllamaClient_RejectsAnAttachmentAboveTheSizeLimit()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var attachment = new ChatAttachment("big.txt", "text/plain", new string('x', Constants.MaxAttachmentBytes + 1));
        var message = new ChatMessage(MessageRole.User, "big", DateTimeOffset.Now, Attachments: [attachment]);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => new OllamaClient(http).ChatAsync("test", [message]));

        Assert.Contains("is too large", error.Message);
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
    public async Task OllamaClient_SendsGenerationOptionsAndKeepAliveInChatRequest()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var options = new GenerationOptions
        {
            Temperature = 0.7,
            TopP = 0.9,
            NumContext = 8192,
            NumPredict = 256,
            Seed = 42,
            KeepAlive = "5m"
        };

        await new OllamaClient(http).ChatTurnAsync("test", [new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now)], [], options: options);

        using var document = JsonDocument.Parse(handler.RequestBody!);
        var root = document.RootElement;
        var sent = root.GetProperty("options");
        Assert.Equal(0.7, sent.GetProperty("temperature").GetDouble(), 6);
        Assert.Equal(0.9, sent.GetProperty("top_p").GetDouble(), 6);
        Assert.Equal(8192, sent.GetProperty("num_ctx").GetInt32());
        Assert.Equal(256, sent.GetProperty("num_predict").GetInt32());
        Assert.Equal(42, sent.GetProperty("seed").GetInt32());
        Assert.Equal("5m", root.GetProperty("keep_alive").GetString());
    }

    [Fact]
    public async Task OllamaClient_SendsNumericKeepAliveAsNumber()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new OllamaClient(http).ChatTurnAsync("test", [], [], options: new GenerationOptions { KeepAlive = "-1" });

        using var document = JsonDocument.Parse(handler.RequestBody!);
        var root = document.RootElement;
        Assert.Equal(-1, root.GetProperty("keep_alive").GetInt64());
        Assert.False(root.TryGetProperty("options", out _));
    }

    [Fact]
    public async Task OllamaClient_OmitsOptionsAndKeepAliveWhenNotConfigured()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new OllamaClient(http).ChatAsync("test", []);

        using var document = JsonDocument.Parse(handler.RequestBody!);
        var root = document.RootElement;
        Assert.False(root.TryGetProperty("options", out _));
        Assert.False(root.TryGetProperty("keep_alive", out _));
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
