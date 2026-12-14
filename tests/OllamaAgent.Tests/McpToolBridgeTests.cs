using System.Text.Json;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The bridge decides which servers become plugins and when the registry has to be refreshed. A server that
/// cannot connect must contribute nothing instead of leaving a broken tool in the model's list.
/// </summary>
public sealed class McpToolBridgeTests
{
    private static McpServerConfig Server(string name) => new(name, Command: "node");

    private static McpToolDescriptor Tool(string name) => new(name, "d", JsonDocument.Parse("{}").RootElement);

    [Fact]
    public async Task LoadAsync_PublishesOnePluginPerServerWithTools()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["a"] = new StubMcpConnection { Tools = [Tool("one")] };
        factory.PerServer["b"] = new StubMcpConnection { Tools = [Tool("two"), Tool("three")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Server("a"), Server("b")]);

        Assert.Equal(2, bridge.Plugins.Count);
        Assert.Equal(3, bridge.Plugins.Sum(plugin => plugin.Definitions.Count));
    }

    [Fact]
    public async Task LoadAsync_SkipsServersWithoutTools()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["empty"] = new StubMcpConnection();
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Server("empty")]);

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task LoadAsync_SkipsServersThatFailToConnect()
    {
        var factory = new StubMcpFactory { Failure = new InvalidOperationException("boom") };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Server("broken")]);

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task LoadAsync_SkipsAServerWhoseToolsAreAllFilteredOut()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["srv"] = new StubMcpConnection { Tools = [Tool("drop")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([new McpServerConfig("srv", Command: "node", EnabledTools: ["keep"])]);

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task LoadAsync_RaisesChangedAfterRebuilding()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["srv"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));
        var raised = 0;
        bridge.Changed += (_, _) => raised++;

        await bridge.LoadAsync([Server("srv")]);

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task LoadAsync_DropsAPluginWhenItsServerLeavesTheConfiguration()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["srv"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Server("srv")]);
        await bridge.LoadAsync([]);

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task RefreshAsync_ReconnectsAndPicksUpANewToolList()
    {
        var factory = new StubMcpFactory();
        var connection = new StubMcpConnection { Tools = [Tool("one")] };
        factory.PerServer["srv"] = connection;
        await using var bridge = new McpToolBridge(new McpServerHost(factory));
        await bridge.LoadAsync([Server("srv")]);

        factory.PerServer["srv"] = new StubMcpConnection { Tools = [Tool("one"), Tool("two")] };
        await bridge.RefreshAsync();

        Assert.Equal(2, Assert.Single(bridge.Plugins).Definitions.Count);
    }

    [Fact]
    public async Task DisposeAsync_StopsListeningToTheHost()
    {
        var factory = new StubMcpFactory();
        var connection = new StubMcpConnection { Tools = [Tool("one")] };
        factory.PerServer["srv"] = connection;
        var bridge = new McpToolBridge(new McpServerHost(factory));
        await bridge.LoadAsync([Server("srv")]);
        var raised = 0;
        bridge.Changed += (_, _) => raised++;
        await bridge.DisposeAsync();

        // The host is disposed by the container; the bridge must not react to it after it was disposed.
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task Plugins_AreEmptyBeforeAnyConfigurationIsApplied()
    {
        await using var bridge = new McpToolBridge(new McpServerHost(new StubMcpFactory()));

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task ARemoteServerIsSkippedWhenThePolicyDisablesRemoteMcp()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["remote"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Remote()], new ToolPolicy { AllowRemoteMcp = false, AllowNetwork = true });

        Assert.Empty(bridge.Plugins);
        Assert.Empty(factory.Connected);
    }

    [Fact]
    public async Task ARemoteServerIsSkippedWhenNetworkAccessIsDisabled()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["remote"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Remote()], new ToolPolicy { AllowRemoteMcp = true, AllowNetwork = false });

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task ARemoteServerOverPlainHttpIsSkippedOutsideTheLoopbackInterface()
    {
        var factory = new StubMcpFactory();
        await using var bridge = new McpToolBridge(new McpServerHost(factory));
        var policy = new ToolPolicy { AllowRemoteMcp = true, AllowNetwork = true };

        await bridge.LoadAsync([new McpServerConfig("remote", Url: "http://example.test/mcp")], policy);

        Assert.Empty(bridge.Plugins);
    }

    [Fact]
    public async Task ARemoteServerOnTheLoopbackInterfaceMayUsePlainHttp()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["local"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));
        var policy = new ToolPolicy { AllowRemoteMcp = true, AllowNetwork = true };

        await bridge.LoadAsync([new McpServerConfig("local", Url: "http://localhost:8080/mcp")], policy);

        Assert.Single(bridge.Plugins);
    }

    [Fact]
    public async Task AStdioServerIgnoresTheNetworkPolicy()
    {
        var factory = new StubMcpFactory();
        factory.PerServer["srv"] = new StubMcpConnection { Tools = [Tool("one")] };
        await using var bridge = new McpToolBridge(new McpServerHost(factory));

        await bridge.LoadAsync([Server("srv")], new ToolPolicy { AllowRemoteMcp = false, AllowNetwork = false });

        Assert.Single(bridge.Plugins);
    }

    private static McpServerConfig Remote() => new("remote", Url: "https://example.test/mcp", Transport: McpTransportKind.StreamableHttp);
}
