using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The MCP SDK is exercised against a real Streamable HTTP endpoint: this is the only test that proves the
/// transport wiring (initialize, notifications, tools/list, tools/call) works over HTTP, not just in a stub.
/// </summary>
/// <remarks>
/// The server is a plain <see cref="HttpListener"/> on the loopback interface, so the test stays offline and
/// deterministic while still going through the SDK's HTTP transport, session handling and JSON-RPC framing.
/// It joins the LoopbackPorts collection: its listener probes an ephemeral port the same way the OAuth tests
/// do, and two classes probing at once can be handed the same port number.
/// </remarks>
[Collection("LoopbackPorts")]
public sealed class McpRemoteIntegrationTests : IAsyncLifetime
{
    private FakeMcpServer? _server;

    public async Task InitializeAsync()
    {
        _server = new FakeMcpServer();
        await _server.StartAsync();
    }

    public Task DisposeAsync()
    {
        _server?.DisposeAsync().AsTask();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ConnectAsync_ListsAndCallsToolsOverStreamableHttp()
    {
        var factory = new SdkMcpClientFactory();
        await using var connection = await factory.ConnectAsync(
            new McpServerConfig("remote", Url: _server!.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None);

        var tools = await connection.ListToolsAsync(CancellationToken.None);
        var call = await connection.CallToolAsync("echo", """{"text":"hello"}""", CancellationToken.None);

        Assert.Single(tools);
        Assert.Equal("echo", tools[0].Name);
        Assert.False(call.IsError);
        Assert.Contains("hello", call.Text);
    }

    [Fact]
    public async Task ConnectAsync_FailsWhenTheEndpointAnswersWithAnError()
    {
        var failing = new FakeMcpServer { FailAll = true };
        await failing.StartAsync();
        var factory = new SdkMcpClientFactory();

        await Assert.ThrowsAnyAsync<Exception>(() => factory.ConnectAsync(
            new McpServerConfig("remote", Url: failing.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None));
    }

    [Fact]
    public async Task ConnectAsync_ListsResourcesAndReadsTextAndBinaryContent()
    {
        var factory = new SdkMcpClientFactory();
        await using var connection = await factory.ConnectAsync(
            new McpServerConfig("remote", Url: _server!.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None);

        var resources = await connection.ListResourcesAsync(CancellationToken.None);
        var read = await connection.ReadResourceAsync("file:///a.txt", CancellationToken.None);

        Assert.Single(resources);
        Assert.Equal("A", resources[0].Name);
        Assert.Equal("file:///a.txt", resources[0].Uri);
        Assert.False(read.IsError);
        Assert.Contains("hello", read.Text);
        Assert.Contains("binary resource", read.Text);
    }

    [Fact]
    public async Task ConnectAsync_ListsPromptsAndGetsOne()
    {
        var factory = new SdkMcpClientFactory();
        await using var connection = await factory.ConnectAsync(
            new McpServerConfig("remote", Url: _server!.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None);

        var prompts = await connection.ListPromptsAsync(CancellationToken.None);
        var prompt = await connection.GetPromptAsync("greet", """{"who":"world"}""", CancellationToken.None);

        Assert.Single(prompts);
        Assert.Equal("greet", prompts[0].Name);
        Assert.Single(prompts[0].Arguments);
        Assert.False(prompt.IsError);
        Assert.Contains("User: Hello", prompt.Text);
        Assert.Contains("Assistant: [image]", prompt.Text);
    }

    [Fact]
    public async Task ConnectAsync_ReportsErrorsFromResourcesAndPrompts()
    {
        var failing = new FakeMcpServer { ErrorMethods = ["resources/list", "resources/read", "prompts/list", "prompts/get"] };
        await failing.StartAsync();
        var factory = new SdkMcpClientFactory();
        await using var connection = await factory.ConnectAsync(
            new McpServerConfig("remote", Url: failing.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None);

        Assert.Empty(await connection.ListResourcesAsync(CancellationToken.None));
        Assert.Empty(await connection.ListPromptsAsync(CancellationToken.None));
        Assert.True((await connection.ReadResourceAsync("file:///a.txt", CancellationToken.None)).IsError);
        Assert.True((await connection.GetPromptAsync("greet", "{}", CancellationToken.None)).IsError);
    }

    [Fact]
    public async Task CallToolAsync_RejectsArgumentsThatAreNotAJsonObject()
    {
        var factory = new SdkMcpClientFactory();
        await using var connection = await factory.ConnectAsync(
            new McpServerConfig("remote", Url: _server!.Url.ToString(), Transport: McpTransportKind.StreamableHttp),
            CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => connection.CallToolAsync("echo", "[1,2]", CancellationToken.None));
    }

    [Fact]
    public async Task ConnectAsync_FailsForAStdioServerThatCannotStart()
    {
        var factory = new SdkMcpClientFactory();

        await Assert.ThrowsAnyAsync<Exception>(() => factory.ConnectAsync(
            new McpServerConfig("stdio", Command: "definitely-not-a-real-mcp-server-command"),
            CancellationToken.None));
    }

    /// <summary>
    /// A minimal Streamable HTTP MCP server: it answers initialize, notifications, tools/list and tools/call
    /// with plain JSON-RPC responses, which is all the SDK needs for a synchronous exchange.
    /// </summary>
    private sealed class FakeMcpServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stopping = new();
        private Task? _loop;
        public bool FailAll { get; init; }
        public IReadOnlyCollection<string> ErrorMethods { get; init; } = [];
        public Uri Url { get; }
        public List<string> Requests { get; } = [];

        public FakeMcpServer()
        {
            var port = FreePort();
            Url = new Uri($"http://127.0.0.1:{port}/mcp");
            _listener.Prefixes.Add(Url.GetLeftPart(UriPartial.Path) + "/");
        }

        public Task StartAsync()
        {
            _listener.Start();
            _loop = Task.Run(LoopAsync);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _stopping.Cancel();
            _listener.Stop();
            return ValueTask.CompletedTask;
        }

        private async Task LoopAsync()
        {
            while (!_stopping.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync().WaitAsync(_stopping.Token); }
                catch (OperationCanceledException) { return; }
                catch (HttpListenerException) { return; }
                catch (ObjectDisposedException) { return; }

                _ = Task.Run(() => HandleAsync(context), CancellationToken.None);
            }
        }

        private async Task HandleAsync(HttpListenerContext context)
        {
            try
            {
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync();
                Requests.Add(body);

                if (FailAll)
                {
                    context.Response.StatusCode = 500;
                    context.Response.Close();
                    return;
                }

                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                var isBatch = root.ValueKind == JsonValueKind.Array;
                var request = isBatch ? root[0] : root;
                var method = request.GetProperty("method").GetString();
                object? id = request.TryGetProperty("id", out var idElement) ? idElement.Clone() : null;

                if (id is null || method == "notifications/initialized")
                {
                    context.Response.StatusCode = 202;
                    context.Response.Close();
                    return;
                }

                if (method is not null && ErrorMethods.Contains(method))
                {
                    await WriteSseAsync(context, JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id,
                        error = new { code = -32601, message = "Method not found" }
                    }));
                    return;
                }

                var result = method switch
                {
                    "initialize" => InitializeResult(),
                    "tools/list" => ToolsListResult(),
                    "tools/call" => ToolCallResult(request),
                    "resources/list" => ResourcesListResult(),
                    "resources/read" => ResourcesReadResult(),
                    "prompts/list" => PromptsListResult(),
                    "prompts/get" => PromptGetResult(),
                    // The SDK probes server/discover first; listing only initialize-era versions makes it
                    // fall back to the initialize handshake, which is what this server speaks.
                    "server/discover" => new { supportedVersions = new[] { "2025-06-18" }, capabilities = new { tools = new { } } },
                    _ => new { }
                };

                await WriteSseAsync(context, JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0",
                    id,
                    result
                }));
            }
            catch (Exception)
            {
                try { context.Response.StatusCode = 500; context.Response.Close(); } catch (ObjectDisposedException) { }
            }
        }

        private static object InitializeResult() => new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { tools = new { listChanged = false } },
            serverInfo = new { name = "fake-mcp", version = "1.0.0" }
        };

        private static object ToolsListResult() => new
        {
            tools = new[]
            {
                new
                {
                    name = "echo",
                    description = "Echoes the text back.",
                    inputSchema = new { type = "object", properties = new { text = new { type = "string" } }, required = new[] { "text" } }
                }
            }
        };

        private static object ToolCallResult(JsonElement request)
        {
            var text = request.TryGetProperty("params", out var parameters)
                && parameters.TryGetProperty("arguments", out var arguments)
                && arguments.TryGetProperty("text", out var textElement)
                    ? textElement.GetString()
                    : "";
            return new { content = new[] { new { type = "text", text = "echo: " + text } }, isError = false };
        }

        private static object ResourcesListResult() => new
        {
            resources = new[]
            {
                new
                {
                    uri = "file:///a.txt",
                    name = "A",
                    description = "A text resource",
                    mimeType = "text/plain"
                }
            }
        };

        private static object ResourcesReadResult() => new
        {
            contents = new object[]
            {
                new { uri = "file:///a.txt", mimeType = "text/plain", text = "hello" },
                new { uri = "file:///b.bin", mimeType = "application/octet-stream", blob = "AQID" }
            }
        };

        private static object PromptsListResult() => new
        {
            prompts = new[]
            {
                new
                {
                    name = "greet",
                    description = "Greets the user",
                    arguments = new[]
                    {
                        new { name = "who", description = "Who to greet", required = true }
                    }
                }
            }
        };

        private static object PromptGetResult() => new
        {
            description = "Greets the user",
            messages = new object[]
            {
                new { role = "user", content = new { type = "text", text = "Hello" } },
                new { role = "assistant", content = new { type = "image", data = "AQID", mimeType = "image/png" } }
            }
        };

        /// <summary>
        /// A single JSON-RPC reply in the POST body: the SDK reads either a JSON body or an SSE stream, and
        /// the plain body keeps this server small and deterministic.
        /// </summary>
        private static async Task WriteSseAsync(HttpListenerContext context, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
    }
}
