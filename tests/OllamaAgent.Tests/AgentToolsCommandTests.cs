using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentToolsCommandTests
{
    [Fact]
    public async Task AgentTools_ToolchainDiscoversDotnetFromPath()
    {
        var result = await new AgentTools().ExecuteAsync("toolchain", "{}");

        Assert.True(result.Success, result.Output);
        Assert.Contains("dotnet", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_BuildRunsToolResolvedFromPath()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("build", "{\"tool\":\"dotnet\",\"arguments\":\"--version\"}");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentTools_TimesOutLongRunningCommand()
    {
        var command = OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1" : "sleep 2";
        var tool = new AgentTools(commandTimeout: TimeSpan.FromMilliseconds(100), policy: new ToolPolicy(AllowedCommandPrefixes: [command.Split(' ')[0]], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", command);

        Assert.False(result.Success);
        Assert.Contains("timed out", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_CancellationStopsLongRunningCommand()
    {
        using var cancellation = new CancellationTokenSource();
        var command = OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1" : "sleep 2";
        var tool = new AgentTools(commandTimeout: TimeSpan.FromSeconds(10), policy: new ToolPolicy(AllowedCommandPrefixes: [command.Split(' ')[0]], UnrestrictedTools: false), approval: new RecordingApproval(true));
        var execution = tool.ExecuteAsync("command", command, cancellation.Token);

        await Task.Delay(100);
        cancellation.Cancel();
        var result = await execution;

        Assert.False(result.Success);
        Assert.Contains("cancel", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_DeniesCommandsWhenRestrictedModeIsExplicitlyEnabled()
    {
        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: false), approval: new RecordingApproval(true)).ExecuteAsync("command", "echo safe");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RunsAllowedCommandWithoutShell()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --version & whoami");

        Assert.False(result.Success);
        Assert.DoesNotContain("Microsoft", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_PassesArgumentsWithoutShellExpansion()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --version");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentTools_RejectsShellCommandsByDefault()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("command", "echo unrestricted");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_AllowsCommandsOnlyWithExplicitUnrestrictedPolicy()
    {
        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: true), approval: new RecordingApproval(true)).ExecuteAsync("command", "dotnet --version");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentTools_NormalizesJsonStyleQuotesForPowerShell()
    {
        if (!OperatingSystem.IsWindows()) return;

        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: true), approval: new RecordingApproval(true)).ExecuteAsync(
            "command",
            "powershell -NoProfile -Command \"Write-Output \\\"quoted\\\"\"");

        Assert.True(result.Success, result.Output);
        Assert.Contains("quoted", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsUnclosedArgumentQuote()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet \"--version");

        Assert.False(result.Success);
        Assert.Contains("quote", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("echo safe & whoami")]
    [InlineData("echo safe; whoami")]
    [InlineData("echo $(whoami)")]
    [InlineData("echo safe\nwhoami")]
    public async Task AgentTools_RejectsShellComposition(string command)
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["echo"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", command);

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsCommandOutsideAllowlist()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["echo"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "whoami");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RequiresApprovalForConfiguredTools()
    {
        var approval = new RecordingApproval(false);
        var tool = new AgentTools(policy: new ToolPolicy(ConfirmationRequiredTools: ["command"]), approval: approval);

        var result = await tool.ExecuteAsync("command", "echo safe");

        Assert.False(result.Success);
        Assert.Contains("approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("command", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_LimitsCommandOutputWithoutBlockingProcess()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], MaxOutputLength: 8), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --list-runtimes");

        Assert.True(result.Success);
        Assert.Contains("output truncated", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsToolchainOutsideAllowlist()
    {
        var result = await new AgentTools().ExecuteAsync("toolchain", "{\"tool\":\"sh\"}");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsBuildToolOutsideAllowlist()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true))
            .ExecuteAsync("build", "{\"tool\":\"sh\",\"arguments\":\"--version\"}");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }
}
