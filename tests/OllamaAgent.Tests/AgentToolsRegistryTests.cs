using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentToolsRegistryTests
{
    [Fact]
    public void AgentTools_DefinitionsComeFromSingleRegistry()
    {
        var tools = new AgentTools();

        var definitions = tools.GetDefinitions(tools.Names);

        Assert.Equal(tools.Names.Order(), definitions.Select(x => x.Function.Name).Order());
        Assert.All(definitions, definition => Assert.False(string.IsNullOrWhiteSpace(definition.Function.Description)));
    }

    [Fact]
    public void AgentTools_EveryBuiltInToolAdvertisesItsParameters()
    {
        // A tool registered without a schema still reaches the model, but as an object with no properties:
        // the model can then never send the argument the handler reads, and the tool looks broken rather
        // than unimplemented. "process" is the only tool that legitimately takes no argument.
        var tools = new AgentTools();

        var withoutProperties = tools.GetDefinitions(tools.Names)
            .Where(definition => definition.Function.Parameters.Properties.Count == 0)
            .Select(definition => definition.Function.Name)
            .ToArray();

        Assert.Equal(["process"], withoutProperties);
    }

    [Fact]
    public void AgentTools_DefaultPolicyDoesNotAllowCommands()
    {
        Assert.Empty(new ToolPolicy().AllowedCommandPrefixes);
    }

    [Fact]
    public async Task AgentTools_RejectsUnknownTool()
    {
        var result = await new AgentTools().ExecuteAsync("unknown_tool", "argument");

        Assert.False(result.Success);
        Assert.Contains("disabled", result.Output, StringComparison.OrdinalIgnoreCase);
    }
}
