using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// External tool names are the contract between an MCP server's arbitrary vocabulary and the bounded name
/// shape Ollama accepts, so the flattening rules and the owner key are pinned here.
/// </summary>
public sealed class McpToolNamingTests
{
    [Theory]
    [InlineData("sourcecraft", "GetIssue", "sourcecraft__GetIssue")]
    [InlineData("my server", "create issue", "my_server__create_issue")]
    [InlineData("My.Server", "ListRuns", "My_Server__ListRuns")]
    [InlineData("srv", "a...b", "srv__a_b")]
    [InlineData("srv", "__tool", "srv__tool")]
    [InlineData("srv", "tool__", "srv__tool")]
    [InlineData("srv", "a___b", "srv__a_b")]
    [InlineData("", "tool", "server__tool")]
    [InlineData("srv", "", "srv__tool")]
    [InlineData("srv", "!!!", "srv__tool")]
    public void BuildFlattensServerAndToolIntoOneName(string server, string tool, string expected)
        => Assert.Equal(expected, McpToolNaming.Build(server, tool));

    [Fact]
    public void BuildKeepsTheTotalLengthWithinTheModelLimit()
    {
        var name = McpToolNaming.Build(new string('s', 200), new string('t', 200));

        Assert.True(name.Length <= Constants.MaxToolNameLength, $"name is {name.Length} characters: {name}");
        Assert.StartsWith(new string('s', Constants.MaxMcpServerNameLength) + McpToolNaming.Separator, name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("filesystem", false)]
    [InlineData("git_status", false)]
    [InlineData("project_docs_search", false)]
    [InlineData("plugin_echo", false)]
    [InlineData("sourcecraft__GetIssue", true)]
    [InlineData("__tool", false)]
    [InlineData("srv__", false)]
    [InlineData("", false)]
    public void IsExternalToolUsesTheSeparatorWithBothSidesPresent(string name, bool expected)
        => Assert.Equal(expected, McpToolNaming.IsExternalTool(name));

    [Theory]
    [InlineData("sourcecraft__GetIssue", "sourcecraft")]
    [InlineData("My_Server__ListRuns", "my_server")]
    [InlineData("filesystem", "")]
    [InlineData("git_status", "")]
    public void ServerKeyNamesTheOwnerInOneCanonicalForm(string name, string expected)
        => Assert.Equal(expected, McpToolNaming.ServerKey(name));

    [Fact]
    public void ServerPrefixMatchesThePrefixBuildProduces()
        => Assert.StartsWith(McpToolNaming.ServerPrefix("my server"), McpToolNaming.Build("my server", "CreateIssue"), StringComparison.Ordinal);
}
