using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentToolsGitTests
{
    [Fact]
    public async Task AgentTools_RequiresApprovalForGitWriteTools()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("git_commit", "-m \"test\"");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("git_commit", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_RequiresApprovalForLegacyGitWriteCommands()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("git", "push origin master");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("git", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_DoesNotRequireApprovalForGitReadTool()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        await tools.ExecuteAsync("git_status", "--short");

        Assert.Null(approval.ToolName);
    }

    [Theory]
    [InlineData("git_status", "--short", "Command: git status --short")]
    [InlineData("git_commit", "-m \"message\"", "Command: git commit -m \"message\"")]
    [InlineData("git", "push origin master", "Command: git push origin master")]
    public void AgentTools_BuildsGitPreviewBeforeApproval(string name, string argument, string expected)
    {
        Assert.Equal(expected, AgentTools.BuildToolPreview(name, argument));
    }

    [Theory]
    [InlineData("-C repo push")]
    [InlineData("-c user.name=x commit")]
    [InlineData("--git-dir=.git reset --hard")]
    [InlineData("branch -D main")]
    [InlineData("tag v1.0")]
    [InlineData("remote add origin https://example.com/repo.git")]
    public void AgentTools_GitAliasDetectsWriteOperations(string argument)
    {
        Assert.True(new AgentTools().RequiresApproval("git", argument));
    }

    [Theory]
    [InlineData("status --short")]
    [InlineData("log --oneline -5")]
    [InlineData("diff")]
    [InlineData("branch")]
    [InlineData("branch -a")]
    [InlineData("tag -l v*")]
    [InlineData("remote -v")]
    [InlineData("config user.name")]
    [InlineData("--version")]
    public void AgentTools_GitAliasAllowsReadOperations(string argument)
    {
        Assert.False(new AgentTools().RequiresApproval("git", argument));
    }

    [Fact]
    public void AgentTools_GitBranchWriteRequiresApproval()
    {
        Assert.True(new AgentTools().RequiresApproval("git_branch", "-D main"));
        Assert.True(new AgentTools().RequiresApproval("git_branch", "feature"));
        Assert.False(new AgentTools().RequiresApproval("git_branch", "-a"));
    }

    [Fact]
    public void AgentTools_GitOutputOptionRequiresApproval()
    {
        Assert.True(new AgentTools().RequiresApproval("git_diff", "--output=patch.txt"));
        Assert.True(new AgentTools().RequiresApproval("git_log", "--output patch.txt"));
    }

    [Fact]
    public async Task AgentTools_RejectsGitConfigOverride()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", "-c core.pager=calc log");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsGitPathOutsidePolicy()
    {
        var allowed = Directory.CreateTempSubdirectory("ollama-agent-git-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-git-outside-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName], UnrestrictedTools: false));
            var result = await tool.ExecuteAsync("git", $"-C \"{outside.FullName}\" status");

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            allowed.Delete(true);
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsGitOutputOutsidePolicy()
    {
        var allowed = Directory.CreateTempSubdirectory("ollama-agent-git-output-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-git-output-outside-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var output = Path.Combine(outside.FullName, "patch.txt");
            var result = await tool.ExecuteAsync("git_diff", $"--output=\"{output}\"");

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            allowed.Delete(true);
            outside.Delete(true);
        }
    }

    [Theory]
    [InlineData("push --exec=calc")]
    [InlineData("fetch --upload-pack=calc")]
    [InlineData("diff --ext-diff")]
    [InlineData("log --textconv")]
    [InlineData("--exec-path=calc status")]
    [InlineData("status --config-env=foo=bar")]
    [InlineData("status -c core.pager=calc")]
    public async Task AgentTools_RejectsDangerousGitOptionsAnywhere(string argument)
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", argument);

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsUnknownGitSubcommand()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", "malicious-alias");

        Assert.False(result.Success);
        Assert.Contains("subcommand is not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentTools_GitApprovalHandlesTypedArguments()
    {
        var tools = new AgentTools();

        Assert.True(tools.RequiresApproval("git", "{\"arguments\":\"push origin master\"}"));
        Assert.False(tools.RequiresApproval("git", "{\"arguments\":\"status --short\"}"));
        Assert.True(tools.RequiresApproval("git_branch", "{\"arguments\":\"-D main\"}"));
        Assert.Equal("git push", AgentTools.BuildApprovalKey("git", "{\"arguments\":\"push origin master\"}"));
    }
}
