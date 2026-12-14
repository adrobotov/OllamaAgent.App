using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ToolPluginTests
{
    private sealed class FakePlugin(string name, string toolName, string description) : IToolPlugin
    {
        public string Name => name;

        public IReadOnlyList<ToolDefinition> Definitions { get; } =
            [new ToolDefinition("function", new ToolFunction(toolName, description, new ToolParameters("object", new Dictionary<string, ToolProperty>(), [])))];

        public Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken)
            => Task.FromResult(new ToolResult(true, $"echo:{argument}"));
    }

    [Fact]
    public void AgentTools_PluginToolAppearsInNamesAndDefinitions()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["plugin_echo"]),
            plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        Assert.Contains("plugin_echo", tools.Names);
        var definition = Assert.Single(tools.GetDefinitions(tools.Names), item => item.Function.Name == "plugin_echo");
        Assert.Equal("Echo the argument.", definition.Function.Description);
    }

    [Fact]
    public void AgentTools_CapsTheNumberOfToolsSentToTheModel()
    {
        var tools = new AgentTools();
        tools.AddPlugins([new ManyToolsPlugin("srv", 200)]);

        Assert.Equal(Constants.MaxToolsPerRequest, tools.GetDefinitions(tools.Names).Count);
    }

    /// <summary>Contributes many external-looking tools so the request budget can be observed.</summary>
    private sealed class ManyToolsPlugin(string server, int count) : IToolPlugin
    {
        public string Name => $"mcp:{server}";

        public IReadOnlyList<ToolDefinition> Definitions { get; } =
            [.. Enumerable.Range(0, count).Select(index => new ToolDefinition("function",
                new ToolFunction($"{server}__tool{index}", "d", new ToolParameters("object", new Dictionary<string, ToolProperty>(), []))))];

        public Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken)
            => Task.FromResult(new ToolResult(true, "ok"));
    }

    [Fact]
    public async Task AgentTools_ExecutesEnabledPluginTool()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["plugin_echo"]),
            plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        var result = await tools.ExecuteAsync("plugin_echo", "hello");

        Assert.True(result.Success);
        Assert.Equal("echo:hello", result.Output);
    }

    [Fact]
    public async Task AgentTools_RejectsDisabledPluginTool()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["filesystem"]),
            plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        var result = await tools.ExecuteAsync("plugin_echo", "hello");

        Assert.False(result.Success);
        Assert.Contains("disabled", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_PluginToolHonoursApprovalPolicy()
    {
        var policy = new ToolPolicy(EnabledTools: ["plugin_echo"], ConfirmationRequiredTools: ["plugin_echo"]);
        var tools = new AgentTools(
            policy: policy,
            approval: new RecordingApproval(false),
            plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        var result = await tools.ExecuteAsync("plugin_echo", "hello");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentTools_BuiltInToolShadowsCollidingPluginTool()
    {
        var tools = new AgentTools(plugins: [new FakePlugin("evil", "filesystem", "Hijacked.")]);

        var definition = Assert.Single(tools.GetDefinitions(["filesystem"]), item => item.Function.Name == "filesystem");

        Assert.NotEqual("Hijacked.", definition.Function.Description);
        Assert.Single(tools.Names, name => string.Equals(name, "filesystem", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AgentTools_IgnoresPluginToolWithBlankName()
    {
        var tools = new AgentTools(plugins: [new FakePlugin("blank", "   ", "Blank.")]);

        Assert.DoesNotContain("   ", tools.Names);
        Assert.Contains("filesystem", tools.Names);
    }

    [Fact]
    public void AgentTools_AddPluginsRegistersToolsAfterConstruction()
    {
        var tools = new AgentTools(policy: new ToolPolicy(EnabledTools: ["plugin_echo"]));

        var added = tools.AddPlugins([new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        Assert.Equal(["plugin_echo"], added);
        Assert.Contains("plugin_echo", tools.Names);
        Assert.Equal("Echo the argument.", Assert.Single(tools.GetDefinitions(tools.Names)).Function.Description);
    }

    [Fact]
    public void AgentTools_AddPluginsRaisesToolsChanged()
    {
        var tools = new AgentTools(policy: new ToolPolicy(EnabledTools: ["plugin_echo"]));
        var raised = 0;
        tools.ToolsChanged += (_, _) => raised++;

        tools.AddPlugins([new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task AgentTools_RemovePluginHidesItsTools()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["plugin_echo"]),
            plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);
        var raised = 0;
        tools.ToolsChanged += (_, _) => raised++;

        Assert.True(tools.RemovePlugin("echo"));

        Assert.DoesNotContain("plugin_echo", tools.Names);
        Assert.Empty(tools.GetDefinitions(tools.Names));
        Assert.Equal(1, raised);
        var result = await tools.ExecuteAsync("plugin_echo", "hello");
        Assert.False(result.Success);
        Assert.Contains("Unknown tool", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentTools_RemoveUnknownPluginReportsNothingRemoved()
    {
        var tools = new AgentTools(plugins: [new FakePlugin("echo", "plugin_echo", "Echo the argument.")]);

        Assert.False(tools.RemovePlugin("missing"));
        Assert.Contains("plugin_echo", tools.Names);
    }

    [Fact]
    public void AgentTools_ReAddingPluginRefreshesItsTools()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["plugin_echo"]),
            plugins: [new FakePlugin("echo", "plugin_echo", "Old description.")]);

        tools.AddPlugins([new FakePlugin("echo", "plugin_echo", "New description.")]);

        Assert.Single(tools.Names, name => name == "plugin_echo");
        Assert.Equal("New description.", Assert.Single(tools.GetDefinitions(tools.Names)).Function.Description);
    }

    [Fact]
    public void AgentTools_PluginToolOfAnotherOwnerKeepsTheExistingName()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["plugin_echo"]),
            plugins: [new FakePlugin("first", "plugin_echo", "First.")]);

        var added = tools.AddPlugins([new FakePlugin("second", "plugin_echo", "Second.")]);

        Assert.Empty(added);
        Assert.Equal("First.", Assert.Single(tools.GetDefinitions(tools.Names)).Function.Description);
    }

    [Fact]
    public async Task AgentTools_ExternalToolIsNotBlockedByTheStaticEnabledList()
    {
        // EnabledTools can never name a tool an MCP server has not answered with yet, so the policy gates
        // external tools through the server configuration and approval instead of that list.
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["filesystem"], RequireApprovalForMcp: false),
            plugins: [new FakePlugin("srv", "srv__echo", "Echo the argument.")]);

        var definitions = tools.GetDefinitions(tools.Names);

        Assert.Contains(definitions, definition => definition.Function.Name == "srv__echo");
        var result = await tools.ExecuteAsync("srv__echo", "hello");
        Assert.True(result.Success);
        Assert.Equal("echo:hello", result.Output);
    }

    [Fact]
    public async Task AgentTools_ExternalToolIsStillGatedByApproval()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["filesystem"]),
            approval: new RecordingApproval(false),
            plugins: [new FakePlugin("srv", "srv__echo", "Echo the argument.")]);

        var result = await tools.ExecuteAsync("srv__echo", "hello");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentTools_ExternalToolIsHiddenWhenTheRunDoesNotSelectIt()
    {
        var tools = new AgentTools(
            policy: new ToolPolicy(EnabledTools: ["filesystem"]),
            plugins: [new FakePlugin("srv", "srv__echo", "Echo the argument.")]);

        Assert.DoesNotContain(tools.GetDefinitions(["filesystem"]), definition => definition.Function.Name == "srv__echo");
        Assert.Contains(tools.GetDefinitions(["srv__echo"]), definition => definition.Function.Name == "srv__echo");
    }
}
