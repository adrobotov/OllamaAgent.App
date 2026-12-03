using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ToolApprovalPolicyTests
{
    [Fact]
    public async Task ToolApprovalPolicy_AllowsOnceOnlyOnce()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AllowOnce, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("command", "echo one", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("command", "echo two", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_RemembersAlwaysAllowForExactPath()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("filesystem", "{\"path\":\".\"}", CancellationToken.None));
        Assert.True(await approval.ConfirmAsync("filesystem", "{\"path\":\".\"}", CancellationToken.None));
        Assert.Equal(1, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_RejectsWithoutRemembering()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.Reject, ToolApprovalDecision.AllowOnce);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.False(await approval.ConfirmAsync("command", "echo one", CancellationToken.None));
        Assert.True(await approval.ConfirmAsync("command", "echo two", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_AlwaysAllowDoesNotCoverDifferentCommands()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("command", "dotnet build", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("command", "dotnet test", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_AlwaysAllowIsScopedToGitSubcommand()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("git", "push origin master", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("git", "reset --hard", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_DoesNotPersistAlwaysAllowForHighRiskOperations()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.AlwaysAllow);
        var policy = new ToolApprovalPolicy(prompt);

        Assert.True(await policy.ConfirmAsync("command", "dotnet build", CancellationToken.None));
        Assert.True(await policy.ConfirmAsync("command", "dotnet build", CancellationToken.None));

        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_PersistsAlwaysAllowForReadOnlyGit()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var policy = new ToolApprovalPolicy(prompt);

        Assert.True(await policy.ConfirmAsync("git", "status --short", CancellationToken.None));
        Assert.True(await policy.ConfirmAsync("git", "status --short", CancellationToken.None));

        Assert.Equal(1, prompt.Calls);
    }
}
