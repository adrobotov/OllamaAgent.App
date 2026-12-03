using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class GitCommandPolicyTests
{
    [Fact]
    public void GitCommandPolicy_BuildArgumentsDisablesHooksAndExternalDiff()
    {
        var arguments = GitCommandPolicy.BuildArguments(["diff", "--", "file.txt"], "diff");

        Assert.Equal("-c", arguments[0]);
        Assert.StartsWith("core.hooksPath=", arguments[1], StringComparison.Ordinal);
        Assert.Contains("--no-ext-diff", arguments);
        Assert.Contains("--no-textconv", arguments);
        Assert.True(arguments.IndexOf("--no-ext-diff") < arguments.IndexOf("--"));
    }
}
