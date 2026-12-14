using System.Text.Json;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The host is the part of MCP support that decides when to reconnect, when to give up and what the UI is
/// told. It is written against <see cref="IMcpClientFactory"/> so none of it needs a real server.
/// </summary>
public sealed class McpServerHostTests
{
    private static McpServerConfig Local(string name = "srv", string command = "node", int? timeout = null)
        => new(name, Command: command, TimeoutSeconds: timeout);

    private static McpToolDescriptor Tool(string name) => new(name, "desc", JsonDocument.Parse("{}").RootElement);

    [Fact]
    public async Task ConnectAsync_UsesTheFactoryAndReportsConnected()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);

        var status = await host.ConnectAsync(Local());

        Assert.Equal(McpServerState.Connected, status.State);
        Assert.True(status.IsConnected);
        Assert.Equal(["srv"], factory.Connected.Select(server => server.Name));
    }

    [Fact]
    public async Task ApplyAsync_KeepsAnUnchangedConnectionAndDropsRemovedServers()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);
        var config = Local();

        await host.ApplyAsync([config]);
        await host.ApplyAsync([config]);

        Assert.Single(factory.Connected);
        Assert.Single(factory.Created);

        await host.ApplyAsync([]);

        Assert.All(factory.Created, connection => Assert.True(connection.Disposed));
        Assert.Empty(host.Statuses);
    }

    [Fact]
    public async Task ApplyAsync_ReconnectsAChangedConfiguration()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);

        await host.ApplyAsync([Local()]);
        await host.ApplyAsync([Local(command: "other")]);

        Assert.Equal("other", factory.Connected[^1].Command);
        Assert.Equal(2, factory.Created.Count);
        Assert.True(factory.Created[0].Disposed);
    }

    [Fact]
    public async Task ApplyAsync_SkipsDisabledServersAndDisposesTheirConnections()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);

        await host.ApplyAsync([Local()]);
        await host.ApplyAsync([Local() with { Enabled = false }]);

        Assert.All(factory.Created, connection => Assert.True(connection.Disposed));
        Assert.Empty(host.Statuses);
    }

    [Fact]
    public async Task AFailedServerIsNotRetriedUntilTheBackoffElapses()
    {
        var factory = new FakeClientFactory { Failure = new InvalidOperationException("boom") };
        await using var host = new McpServerHost(factory);

        var first = await host.ConnectAsync(Local());
        var second = await host.ConnectAsync(Local());

        Assert.Equal(McpServerState.Failed, first.State);
        Assert.Equal("boom", first.Error);
        Assert.Equal(McpServerState.Failed, second.State);
        Assert.Equal(1, factory.ConnectAttempts);
    }

    [Fact]
    public async Task GetToolsAsync_CachesTheToolListOnTheConnection()
    {
        var connection = new FakeConnection { Tools = [Tool("a"), Tool("b")] };
        var factory = new FakeClientFactory { Connection = connection };
        await using var host = new McpServerHost(factory);

        var tools = await host.GetToolsAsync("srv", Local());

        Assert.Equal(["a", "b"], tools.Select(tool => tool.Name));
        Assert.Equal(1, connection.ListCalls);
        Assert.Equal(2, host.GetStatus("srv")!.ToolCount);
    }

    [Fact]
    public async Task GetToolsAsync_ReportsFailureWhenTheServerCannotBeReached()
    {
        var factory = new FakeClientFactory { Failure = new InvalidOperationException("boom") };
        await using var host = new McpServerHost(factory);

        Assert.Empty(await host.GetToolsAsync("srv", Local()));
        Assert.Equal(McpServerState.Failed, host.GetStatus("srv")!.State);
    }

    [Fact]
    public async Task CallToolAsync_RetriesOnceAfterTheConnectionDropped()
    {
        var first = new FakeConnection { Tools = [Tool("echo")] };
        var second = new FakeConnection { Tools = [Tool("echo")] };
        var factory = new FakeClientFactory { Connections = [first, second] };
        await using var host = new McpServerHost(factory);
        await host.ConnectAsync(Local());

        first.ThrowOnCall = true;
        var result = await host.CallToolAsync("srv", Local(), "echo", "{}");

        Assert.False(result.IsError);
        Assert.Equal("ok", result.Text);
        Assert.Equal(2, factory.ConnectAttempts);
        Assert.True(first.Disposed);
        Assert.False(second.Disposed);
    }

    [Fact]
    public async Task CallToolAsync_FailsWhenTheServerIsNotConnected()
    {
        var factory = new FakeClientFactory { Failure = new InvalidOperationException("boom") };
        await using var host = new McpServerHost(factory);

        var result = await host.CallToolAsync("srv", Local(), "echo", "{}");

        Assert.True(result.IsError);
        Assert.Contains("not connected", result.Text);
    }

    [Fact]
    public async Task CallToolAsync_TimesOutWithTheServersOwnBudget()
    {
        var connection = new FakeConnection { Delay = TimeSpan.FromSeconds(30) };
        var factory = new FakeClientFactory { Connection = connection };
        await using var host = new McpServerHost(factory, toolTimeout: TimeSpan.FromSeconds(1));

        var result = await host.CallToolAsync("srv", Local("srv", timeout: 1), "echo", "{}");

        Assert.True(result.IsError);
        Assert.Contains("timed out", result.Text);
    }

    [Fact]
    public async Task DisconnectAsync_DropsTheConnectionAndAnnouncesIt()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);
        await host.ConnectAsync(Local());
        var announced = new List<McpServerStatus>();
        host.StatusChanged += (_, status) => announced.Add(status);

        await host.DisconnectAsync("srv");

        Assert.All(factory.Created, connection => Assert.True(connection.Disposed));
        Assert.Null(host.GetStatus("srv"));
        Assert.Contains(announced, status => status.State == McpServerState.Disconnected);
    }

    [Fact]
    public async Task DisposeAsync_ClosesEveryConnection()
    {
        var factory = new FakeClientFactory();
        var host = new McpServerHost(factory);
        await host.ConnectAsync(Local());
        await host.ConnectAsync(Local("other"));

        await host.DisposeAsync();

        Assert.Equal(2, factory.Created.Count(connection => connection.Disposed));
    }

    [Fact]
    public async Task ConnectAsync_RejectsAConfigurationThatCannotBeUsed()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);

        var status = await host.ConnectAsync(new McpServerConfig("srv"));

        Assert.Equal(McpServerState.Failed, status.State);
        Assert.NotNull(status.Error);
        Assert.Empty(factory.Connected);
    }

    [Fact]
    public async Task ApplyAsync_RaisesServerToolsChangedWhenAConnectedServerDrops()
    {
        var factory = new FakeClientFactory();
        await using var host = new McpServerHost(factory);
        await host.ConnectAsync(Local());
        var changed = new List<string>();
        host.ServerToolsChanged += (_, name) => changed.Add(name);
        factory.Created.Single().ThrowOnCall = true;
        factory.Failure = new InvalidOperationException("server is gone");

        await host.CallToolAsync("srv", Local(), "echo", "{}");

        Assert.Contains("srv", changed);
        Assert.Equal(McpServerState.Failed, host.GetStatus("srv")!.State);
    }

    [Fact]
    public async Task GetResourcesAsync_ReturnsTheAdvertisedResources()
    {
        var factory = new FakeClientFactory
        {
            Connection = new FakeConnection
            {
                Resources = [new McpResourceDescriptor("file:///a.md", "a", "readme", "text/markdown")]
            }
        };
        await using var host = new McpServerHost(factory);

        var resources = await host.GetResourcesAsync("srv", Local());

        Assert.Single(resources);
        Assert.Equal("file:///a.md", resources[0].Uri);
    }

    [Fact]
    public async Task GetPromptsAsync_ReturnsTheAdvertisedPrompts()
    {
        var factory = new FakeClientFactory
        {
            Connection = new FakeConnection
            {
                Prompts = [new McpPromptDescriptor("greet", "says hi", [new McpPromptArgument("name", "who", true)])]
            }
        };
        await using var host = new McpServerHost(factory);

        var prompts = await host.GetPromptsAsync("srv", Local());

        Assert.Single(prompts);
        Assert.Equal("greet", prompts[0].Name);
        Assert.True(prompts[0].Arguments[0].Required);
    }

    [Fact]
    public async Task ReadResourceAsync_ReturnsTheServerText()
    {
        var factory = new FakeClientFactory { Connection = new FakeConnection() };
        await using var host = new McpServerHost(factory);

        var result = await host.ReadResourceAsync("srv", Local(), "file:///a.md");

        Assert.False(result.IsError);
        Assert.Equal("resource text", result.Text);
    }

    [Fact]
    public async Task GetPromptAsync_ReturnsTheRenderedPrompt()
    {
        var factory = new FakeClientFactory { Connection = new FakeConnection() };
        await using var host = new McpServerHost(factory);

        var result = await host.GetPromptAsync("srv", Local(), "greet", "{}");

        Assert.False(result.IsError);
        Assert.Equal("prompt text", result.Text);
    }

    [Fact]
    public async Task ReadResourceAsync_ReportsAnUnconnectedServer()
    {
        var factory = new FakeClientFactory { Failure = new InvalidOperationException("boom") };
        await using var host = new McpServerHost(factory);

        var result = await host.ReadResourceAsync("srv", Local(), "file:///a.md");

        Assert.True(result.IsError);
        Assert.Contains("not connected", result.Text);
    }

    private sealed class FakeConnection : IMcpServerConnection
    {
        public IReadOnlyList<McpToolDescriptor> Tools { get; init; } = [];
        public IReadOnlyList<McpResourceDescriptor> Resources { get; init; } = [];
        public IReadOnlyList<McpPromptDescriptor> Prompts { get; init; } = [];
        public TimeSpan Delay { get; init; }
        public bool ThrowOnCall { get; set; }
        public bool Disposed { get; private set; }
        public int ListCalls { get; private set; }

        public async Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(CancellationToken cancellationToken)
        {
            ListCalls++;
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            return Tools;
        }

        public async Task<McpToolCallResult> CallToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            if (ThrowOnCall) throw new IOException("connection dropped");
            await Task.Yield();
            return new McpToolCallResult(false, "ok");
        }

        public Task<IReadOnlyList<McpResourceDescriptor>> ListResourcesAsync(CancellationToken cancellationToken)
            => Task.FromResult(Resources);

        public Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken cancellationToken)
            => Task.FromResult(new McpResourceReadResult(false, "resource text"));

        public Task<IReadOnlyList<McpPromptDescriptor>> ListPromptsAsync(CancellationToken cancellationToken)
            => Task.FromResult(Prompts);

        public Task<McpPromptResult> GetPromptAsync(string promptName, string argumentsJson, CancellationToken cancellationToken)
            => Task.FromResult(new McpPromptResult(false, "prompt text"));

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeClientFactory : IMcpClientFactory
    {
        public IMcpServerConnection? Connection { get; init; }
        public IReadOnlyList<IMcpServerConnection> Connections { get; init; } = [];
        public Exception? Failure { get; set; }
        public List<McpServerConfig> Connected { get; } = [];
        public List<FakeConnection> Created { get; } = [];
        public int ConnectAttempts { get; private set; }

        public Task<IMcpServerConnection> ConnectAsync(McpServerConfig server, CancellationToken cancellationToken)
        {
            ConnectAttempts++;
            Connected.Add(server);
            if (Failure is not null) throw Failure;
            var connection = Connection
                ?? (Connections.Count > 0 ? Connections[Math.Min(ConnectAttempts - 1, Connections.Count - 1)] : new FakeConnection());
            Created.Add((FakeConnection)connection);
            return Task.FromResult<IMcpServerConnection>(connection);
        }
    }
}
