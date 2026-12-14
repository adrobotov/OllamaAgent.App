using System.Text.Json;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The plugin is the boundary between an MCP server and the tool registry: names, schemas, filtering and
/// output cleaning all happen here, so each is pinned without a real server.
/// </summary>
public sealed class McpToolPluginTests
{
    private static McpServerConfig Server(string name = "srv", string[]? enabled = null, string[]? disabled = null)
        => new(name, Command: "node", EnabledTools: enabled, DisabledTools: disabled);

    private static McpToolDescriptor Tool(string name, string description = "does things", string schema = """{"type":"object","properties":{}}""")
        => new(name, description, JsonDocument.Parse(schema).RootElement);

    private static McpToolPlugin Plugin(McpServerConfig server, params McpToolDescriptor[] tools)
        => new(server, tools, new McpServerHost(new StubMcpFactory()));

    [Fact]
    public void Definitions_PrefixEveryToolWithTheServerName()
    {
        var plugin = Plugin(Server(), Tool("get_issue"), Tool("create_issue"));

        Assert.Equal(["srv__get_issue", "srv__create_issue"], plugin.Definitions.Select(definition => definition.Function.Name));
        Assert.Equal("mcp:srv", plugin.Name);
    }

    [Fact]
    public void Definitions_CarryTheServerSchemaThrough()
    {
        var plugin = Plugin(Server(), Tool("search", schema: """
            {"type":"object","properties":{"query":{"type":"string","description":"text"},"limit":{"type":"integer","minimum":1}},"required":["query"],"additionalProperties":false}
            """));

        var parameters = plugin.Definitions[0].Function.Parameters;

        Assert.Equal("object", parameters.Type);
        Assert.Equal(["limit", "query"], parameters.Properties.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal("text", parameters.Properties["query"].Description);
        Assert.Equal(["query"], parameters.Required);
        Assert.False(parameters.Extra["additionalProperties"].GetBoolean());
    }

    [Fact]
    public void Definitions_FallBackToAReadableDescription()
    {
        var plugin = Plugin(Server(), Tool("bare", description: " "));

        Assert.Equal("Tool 'bare' from MCP server 'srv'.", plugin.Definitions[0].Function.Description);
    }

    [Fact]
    public void Definitions_HonourThePerServerToolFilter()
    {
        var allow = Plugin(Server(enabled: ["keep"]), Tool("keep"), Tool("drop"));
        Assert.Equal(["srv__keep"], allow.Definitions.Select(definition => definition.Function.Name));

        var deny = Plugin(Server(disabled: ["drop"]), Tool("keep"), Tool("drop"));
        Assert.Equal(["srv__keep"], deny.Definitions.Select(definition => definition.Function.Name));
    }

    [Fact]
    public void Definitions_KeepTheFirstToolWhenTwoNamesSanitizeTheSame()
    {
        var plugin = Plugin(Server(), Tool("get issue"), Tool("get.issue"));

        Assert.Single(plugin.Definitions);
        Assert.Equal("srv__get_issue", plugin.Definitions[0].Function.Name);
    }

    [Fact]
    public async Task ExecuteAsync_CallsTheServerWithTheUnprefixedName()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection { Result = new McpToolCallResult(false, "done") } };
        var plugin = new McpToolPlugin(Server(), [Tool("get_issue")], new McpServerHost(factory));

        var result = await plugin.ExecuteAsync("srv__get_issue", """{"id":1}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("get_issue", factory.Connection!.LastToolName);
        Assert.Equal("""{"id":1}""", factory.Connection.LastArguments);
    }

    [Fact]
    public async Task ExecuteAsync_MarksExternalOutputAsUntrustedAndStripsMarkup()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection { Result = new McpToolCallResult(false, "<b>bold</b> text") } };
        var plugin = new McpToolPlugin(Server(), [Tool("get_issue")], new McpServerHost(factory));

        var result = await plugin.ExecuteAsync("srv__get_issue", "{}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.StartsWith("[Untrusted external content]", result.Output);
        Assert.Contains("bold text", result.Output);
        Assert.DoesNotContain("<b>", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_ReportsToolErrorsAsFailure()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection { Result = new McpToolCallResult(true, "not found") } };
        var plugin = new McpToolPlugin(Server(), [Tool("get_issue")], new McpServerHost(factory));

        var result = await plugin.ExecuteAsync("srv__get_issue", "{}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("not found", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsANameItDoesNotExpose()
    {
        var plugin = Plugin(Server(), Tool("get_issue"));

        var result = await plugin.ExecuteAsync("srv__delete_everything", "{}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Unknown MCP tool", result.Output);
    }

    [Fact]
    public void ToToolParameters_ReducesAUnionTypeToItsFirstNonNullMember()
    {
        var schema = JsonDocument.Parse("""{"type":"object","properties":{"value":{"type":["null","string"]}}}""").RootElement;

        var parameters = McpToolSchema.ToToolParameters(schema);

        Assert.Equal("string", parameters.Properties["value"].Type);
    }

    [Fact]
    public void ToToolParameters_SurvivesASchemaThatIsNotAnObject()
        => Assert.Equal("object", McpToolSchema.ToToolParameters(JsonDocument.Parse("\"nope\"").RootElement).Type);

    [Fact]
    public void Definitions_AddResourceAndPromptToolsOnlyWhenTheServerAdvertisesThem()
    {
        var withTools = Plugin(Server(), Tool("echo"));
        Assert.Equal(["srv__echo"], withTools.Definitions.Select(definition => definition.Function.Name));

        var factory = new StubMcpFactory { Connection = new StubMcpConnection() };
        var plugin = new McpToolPlugin(Server(), [], new McpServerHost(factory),
            [new McpResourceDescriptor("file:///a.md", "a", "readme", "text/markdown")],
            [new McpPromptDescriptor("greet", "says hi", [new McpPromptArgument("name", "who", true)])]);

        Assert.Equal(
            ["srv__list_resources", "srv__read_resource", "srv__list_prompts", "srv__get_prompt"],
            plugin.Definitions.Select(definition => definition.Function.Name));
    }

    [Fact]
    public async Task ExecuteAsync_ListsResourcesWithUriAndDescription()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection() };
        var plugin = new McpToolPlugin(Server(), [], new McpServerHost(factory),
            [new McpResourceDescriptor("file:///a.md", "a", "readme", "text/markdown")]);

        var result = await plugin.ExecuteAsync("srv__list_resources", "{}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("file:///a.md", result.Output);
        Assert.Contains("readme", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_ReadsAResourceThroughTheServer()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection() };
        var plugin = new McpToolPlugin(Server(), [], new McpServerHost(factory),
            [new McpResourceDescriptor("file:///a.md", "a", "readme", "text/markdown")]);

        var result = await plugin.ExecuteAsync("srv__read_resource", """{"uri":"file:///a.md"}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.StartsWith("[Untrusted external content]", result.Output);
        Assert.Contains("resource text", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_RequiresTheUriAndPromptName()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection() };
        var plugin = new McpToolPlugin(Server(), [], new McpServerHost(factory),
            [new McpResourceDescriptor("file:///a.md", "a", "readme", "text/markdown")],
            [new McpPromptDescriptor("greet", "says hi", [])]);

        var read = await plugin.ExecuteAsync("srv__read_resource", "{}", CancellationToken.None);
        var prompt = await plugin.ExecuteAsync("srv__get_prompt", "{}", CancellationToken.None);

        Assert.False(read.Success);
        Assert.False(prompt.Success);
    }

    [Fact]
    public async Task ExecuteAsync_RendersAPromptThroughTheServer()
    {
        var factory = new StubMcpFactory { Connection = new StubMcpConnection() };
        var plugin = new McpToolPlugin(Server(), [], new McpServerHost(factory), prompts:
            [new McpPromptDescriptor("greet", "says hi", [new McpPromptArgument("name", "who", true)])]);

        var result = await plugin.ExecuteAsync("srv__get_prompt", """{"name":"greet","arguments":{"name":"Ann"}}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("prompt text", result.Output);
    }
}

internal sealed class StubMcpConnection : IMcpServerConnection
{
    public IReadOnlyList<McpToolDescriptor> Tools { get; init; } = [];
    public IReadOnlyList<McpResourceDescriptor> Resources { get; init; } = [];
    public IReadOnlyList<McpPromptDescriptor> Prompts { get; init; } = [];
    public McpToolCallResult Result { get; init; } = new(false, "ok");
    public string? LastToolName { get; private set; }
    public string? LastArguments { get; private set; }

    public Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(CancellationToken cancellationToken)
        => Task.FromResult(Tools);

    public Task<McpToolCallResult> CallToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
    {
        LastToolName = toolName;
        LastArguments = argumentsJson;
        return Task.FromResult(Result);
    }

    public Task<IReadOnlyList<McpResourceDescriptor>> ListResourcesAsync(CancellationToken cancellationToken)
        => Task.FromResult(Resources);

    public Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken cancellationToken)
        => Task.FromResult(new McpResourceReadResult(false, "resource text"));

    public Task<IReadOnlyList<McpPromptDescriptor>> ListPromptsAsync(CancellationToken cancellationToken)
        => Task.FromResult(Prompts);

    public Task<McpPromptResult> GetPromptAsync(string promptName, string argumentsJson, CancellationToken cancellationToken)
        => Task.FromResult(new McpPromptResult(false, "prompt text"));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class StubMcpFactory : IMcpClientFactory
{
    public StubMcpConnection? Connection { get; set; }
    public Exception? Failure { get; set; }
    public Dictionary<string, StubMcpConnection> PerServer { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<McpServerConfig> Connected { get; } = [];

    public Task<IMcpServerConnection> ConnectAsync(McpServerConfig server, CancellationToken cancellationToken)
    {
        Connected.Add(server);
        if (Failure is not null) throw Failure;
        if (PerServer.TryGetValue(server.Name, out var specific)) return Task.FromResult<IMcpServerConnection>(specific);
        return Task.FromResult<IMcpServerConnection>(Connection ??= new StubMcpConnection());
    }
}
