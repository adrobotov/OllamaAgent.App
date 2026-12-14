using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The restriction is the enforcement half of a skill's <c>allowed-tools</c>: the skill tool turns it on,
/// <see cref="AgentTools"/> consults it for every schema and every call, and the run resets it.
/// </summary>
public sealed class SkillToolRestrictionTests
{
    [Fact]
    public void Allows_EverythingWhileInactive()
    {
        var restriction = new SkillToolRestriction();

        Assert.True(restriction.Allows("filesystem"));
        Assert.True(restriction.Allows("srv__echo"));
        Assert.False(restriction.IsActive);
    }

    [Fact]
    public void Allows_OnlyTheListedNamesOnceActive()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["read_file", "srv__echo"]);

        Assert.True(restriction.Allows("read_file"));
        Assert.True(restriction.Allows("srv__echo"));
        Assert.False(restriction.Allows("file_write"));
        Assert.False(restriction.Allows("other__echo"));
    }

    [Fact]
    public void Allows_MatchesAShortNameAgainstAPrefixedTool()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["echo"]);

        Assert.True(restriction.Allows("srv__echo"));
        Assert.True(restriction.Allows("ECHO"));
        Assert.False(restriction.Allows("srv__delete"));
    }

    [Fact]
    public void Restrict_TreatsAnEmptyListAsNoRestriction()
    {
        var restriction = new SkillToolRestriction();

        restriction.Restrict([]);

        Assert.False(restriction.IsActive);
        Assert.True(restriction.Allows("filesystem"));
    }

    [Fact]
    public void Restrict_TrimsAndDeduplicatesTheList()
    {
        var restriction = new SkillToolRestriction();

        restriction.Restrict([" read_file ", "read_file", "  "]);

        Assert.Equal(["read_file"], restriction.Active);
    }

    [Fact]
    public void Reset_ClearsTheActiveList()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["read_file"]);

        restriction.Reset();

        Assert.False(restriction.IsActive);
        Assert.True(restriction.Allows("file_write"));
    }

    [Fact]
    public async Task AgentTools_HidesAToolTheActiveSkillDoesNotAllow()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["srv__echo"]);
        var tools = new AgentTools(policy: new ToolPolicy { RequireApprovalForMcp = false }, skillRestriction: restriction);
        tools.AddPlugins([new StubPlugin("srv__echo"), new StubPlugin("srv__delete")]);

        var definitions = tools.GetDefinitions(tools.Names);

        Assert.Contains(definitions, definition => definition.Function.Name == "srv__echo");
        Assert.DoesNotContain(definitions, definition => definition.Function.Name == "srv__delete");
    }

    [Fact]
    public async Task AgentTools_RejectsACallTheActiveSkillDoesNotAllow()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["srv__echo"]);
        var tools = new AgentTools(policy: new ToolPolicy { RequireApprovalForMcp = false }, skillRestriction: restriction);
        tools.AddPlugins([new StubPlugin("srv__echo"), new StubPlugin("srv__delete")]);

        var result = await tools.ExecuteAsync("srv__delete", "{}");

        Assert.False(result.Success);
        Assert.Contains("not allowed by the active skill", result.Output);
    }

    [Fact]
    public async Task AgentTools_AllowsEveryToolAfterAReset()
    {
        var restriction = new SkillToolRestriction();
        restriction.Restrict(["srv__echo"]);
        var tools = new AgentTools(policy: new ToolPolicy { RequireApprovalForMcp = false }, skillRestriction: restriction);
        tools.AddPlugins([new StubPlugin("srv__echo"), new StubPlugin("srv__delete")]);
        tools.ResetSkillRestriction();

        var result = await tools.ExecuteAsync("srv__delete", "{}");

        Assert.True(result.Success);
    }

    private sealed class StubPlugin(string name) : IToolPlugin
    {
        public string Name => "stub:" + name;
        public IReadOnlyList<ToolDefinition> Definitions { get; } =
        [
            new ToolDefinition("function", new ToolFunction(name, "stub", new ToolParameters("object", new Dictionary<string, ToolProperty>(), [])))
        ];

        public Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken)
            => Task.FromResult(new ToolResult(true, "ok"));
    }
}
