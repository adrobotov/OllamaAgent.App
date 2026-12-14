using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// Covers the four approval decisions together. The interesting cases are the ones where they must agree:
/// a cached "always allow" must never outlive the operation it was granted for, so the preview label and
/// the cache key have to resolve to the same git operation.
/// </summary>
public sealed class ToolApprovalRulesTests
{
    private static readonly string[] NoConfirmationList = [];

    [Theory]
    [InlineData("git_diff", "--stat", "Command: git diff --stat")]
    [InlineData("git_log", "-n 5", "Command: git log -n 5")]
    [InlineData("git_branch", "-a", "Command: git branch -a")]
    [InlineData("git_show", "HEAD", "Command: git show HEAD")]
    [InlineData("git_add", ".", "Command: git add .")]
    [InlineData("git_reset", "--hard", "Command: git reset --hard")]
    [InlineData("git_checkout", "main", "Command: git checkout main")]
    [InlineData("github", "status", "Command: git status")]
    public void PreviewNamesTheOperationForEveryGitTool(string name, string argument, string expected)
    {
        Assert.Equal(expected, ToolApprovalRules.BuildToolPreview(name, argument));
    }

    [Fact]
    public void PreviewLabelsProjectTestAsDotnetTestButKeepsTheRawArgument()
    {
        // project_test gets the friendly command label, yet its argument is not unwrapped the way the git
        // family's is, so the JSON body is appended verbatim. Pinned as-is: changing it is a UI decision.
        Assert.Equal("Command: dotnet test {\"path\":\"App.csproj\"}",
            ToolApprovalRules.BuildToolPreview("project_test", "{\"path\":\"App.csproj\"}"));
    }

    [Fact]
    public void PreviewOmitsArgumentLineWhenGitToolHasNoArguments()
    {
        Assert.Equal("Command: git status", ToolApprovalRules.BuildToolPreview("git_status", "{\"arguments\":\"  \"}"));
    }

    [Fact]
    public void PreviewUnwrapsCommandButStillLabelsItAsATool()
    {
        // Only the git family has a fixed command to name. For command/terminal the label stays "Tool:",
        // but the inner command is unwrapped from the JSON so the user sees what will actually run.
        Assert.Equal("Tool: command" + Environment.NewLine + "Argument: dotnet --version",
            ToolApprovalRules.BuildToolPreview("command", "{\"command\":\"dotnet --version\"}"));
        Assert.Equal("Tool: terminal" + Environment.NewLine + "Argument: ls -la",
            ToolApprovalRules.BuildToolPreview("terminal", "{\"command\":\"ls -la\"}"));
    }

    [Fact]
    public void PreviewUnwrapsWebSearchQueryAndLeavesFilesystemJsonVerbatim()
    {
        Assert.Equal("Tool: web_search" + Environment.NewLine + "Argument: avalonia",
            ToolApprovalRules.BuildToolPreview("web_search", "{\"query\":\"avalonia\"}"));

        // No unwrapping for filesystem tools: showing the raw JSON makes the write target visible in full.
        Assert.Equal("Tool: filesystem_write" + Environment.NewLine + "Argument: {\"path\":\"a.txt\",\"content\":\"b\"}",
            ToolApprovalRules.BuildToolPreview("filesystem_write", "{\"path\":\"a.txt\",\"content\":\"b\"}"));
    }

    [Fact]
    public void PreviewFallsBackToRawArgumentWhenJsonIsMalformed()
    {
        var argument = "{\"command\":";

        Assert.Equal($"Tool: command{Environment.NewLine}Argument: {argument}", ToolApprovalRules.BuildToolPreview("command", argument));
    }

    [Theory]
    [InlineData("git", "{\"arguments\":\"push origin master\"}", true)]
    [InlineData("git", "{\"arguments\":\"status --short\"}", false)]
    [InlineData("github", "{\"arguments\":\"commit -m x\"}", true)]
    [InlineData("git_diff", "{\"arguments\":\"--output=patch.txt\"}", true)]
    [InlineData("git_diff", "{\"arguments\":\"--stat\"}", false)]
    [InlineData("git_branch", "{\"arguments\":\"-D main\"}", true)]
    [InlineData("git_branch", "{\"arguments\":\"-a\"}", false)]
    [InlineData("git_status", "{\"arguments\":\"--short\"}", false)]
    public void RequiresApprovalFollowsTheOperationNotTheToolName(string name, string argument, bool expected)
    {
        Assert.Equal(expected, ToolApprovalRules.RequiresApproval(name, argument, NoConfirmationList));
    }

    [Fact]
    public void UnclosedQuoteNeedsNoApprovalBecauseTheCallIsRejectedEarlier()
    {
        // The handler refuses the argument before it runs, so prompting here would ask about nothing.
        Assert.False(ToolApprovalRules.RequiresApproval("git", "{\"arguments\":\"push \\\"\"}", NoConfirmationList));
        Assert.False(ToolApprovalRules.RequiresApproval("git_diff", "{\"arguments\":\"--stat \\\"\"}", NoConfirmationList));
    }

    [Fact]
    public void ConfirmationListOverridesTheOperationCheck()
    {
        Assert.True(ToolApprovalRules.RequiresApproval("git_status", "--short", ["git_status"]));
        Assert.False(ToolApprovalRules.RequiresApproval("git_status", "--short", ["filesystem_write"]));
    }

    [Theory]
    [InlineData("git", "{\"arguments\":\"push origin master\"}", "git push")]
    [InlineData("git", "{\"arguments\":\"STATUS\"}", "git status")]
    [InlineData("github", "{\"arguments\":\"commit -m x\"}", "git commit")]
    [InlineData("git", "{\"arguments\":\"\\\"\"}", "git")]
    [InlineData("git_diff", "--output=patch.txt", "git_diff")]
    [InlineData("command", "{\"command\":\"dotnet   build\"}", "command dotnet build")]
    [InlineData("terminal", "{\"command\":\"ls -la\"}", "terminal ls -la")]
    [InlineData("build", "{\"tool\":\"DOTNET\",\"arguments\":\"build\"}", "build dotnet")]
    [InlineData("build", "{\"arguments\":\"build\"}", "build ")]
    [InlineData("file_write", "{\"path\":\"C:\\\\a\\\\b.txt\"}", "file_write C:\\a\\b.txt")]
    [InlineData("project_test", "{\"path\":\"App.csproj\"}", "project_test App.csproj")]
    [InlineData("filesystem", "plain-path", "filesystem plain-path")]
    [InlineData("web_search", "{\"query\":\"avalonia\"}", "web_search {\"query\":\"avalonia\"}")]
    public void ApprovalKeyGroupsEveryInvocationOfTheSameOperation(string name, string argument, string expected)
    {
        Assert.Equal(expected, ToolApprovalRules.BuildApprovalKey(name, argument));
    }

    [Fact]
    public void ApprovalKeyNormalizesWhitespaceSoSpacingDoesNotSplitTheCache()
    {
        var loose = ToolApprovalRules.BuildApprovalKey("command", "{\"command\":\"dotnet    build   -c Release\"}");
        var tight = ToolApprovalRules.BuildApprovalKey("command", "{\"command\":\" dotnet build -c Release \"}");

        Assert.Equal("command dotnet build -c Release", loose);
        Assert.Equal(loose, tight);
    }

    [Theory]
    [InlineData("command", "{\"command\":\"dotnet build\"}", false)]
    [InlineData("terminal", "{\"command\":\"ls\"}", false)]
    [InlineData("build", "{\"tool\":\"dotnet\"}", false)]
    [InlineData("project_test", "{\"path\":\"a.csproj\"}", false)]
    [InlineData("git", "{\"arguments\":\"status\"}", true)]
    [InlineData("git", "{\"arguments\":\"push origin master\"}", false)]
    [InlineData("git", "{\"arguments\":\"\\\"\"}", false)]
    [InlineData("git_add", "src", false)]
    [InlineData("git_commit", "-m x", false)]
    [InlineData("git_push", "origin", false)]
    [InlineData("git_reset", "--hard", false)]
    [InlineData("git_checkout", "main", false)]
    [InlineData("git_diff", "{\"arguments\":\"--output=patch.txt\"}", false)]
    [InlineData("git_diff", "{\"arguments\":\"--stat\"}", true)]
    [InlineData("git_branch", "{\"arguments\":\"-D main\"}", false)]
    [InlineData("git_branch", "{\"arguments\":\"-a\"}", true)]
    [InlineData("git_status", "--short", true)]
    [InlineData("filesystem", "src", true)]
    public void AlwaysApprovalIsRefusedForAnythingThatExecutesOrMutates(string name, string argument, bool expected)
    {
        Assert.Equal(expected, ToolApprovalRules.AllowsAlwaysApproval(name, argument));
    }

    [Fact]
    public void CachedGrantCannotOutliveTheOperationItWasGivenFor()
    {
        // The invariant that keeps the four decisions in one file: whenever a call needs approval and the
        // operation is a git write, the always-allow button must be hidden for it. If these ever diverge,
        // the user approves "push" and the cache remembers something else.
        foreach (var argument in new[] { "push origin master", "commit -m x", "reset --hard", "checkout -f main" })
        {
            var json = $"{{\"arguments\":\"{argument}\"}}";

            Assert.True(ToolApprovalRules.RequiresApproval("git", json, NoConfirmationList), argument);
            Assert.False(ToolApprovalRules.AllowsAlwaysApproval("git", json), argument);
            Assert.StartsWith("git ", ToolApprovalRules.BuildApprovalKey("git", json), StringComparison.Ordinal);
            Assert.Contains(argument.Split(' ')[0], ToolApprovalRules.BuildApprovalKey("git", json), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ReadonlyGitOperationCachesUnderItsSubcommandKey()
    {
        var json = "{\"arguments\":\"log -n 5\"}";

        Assert.False(ToolApprovalRules.RequiresApproval("git", json, NoConfirmationList));
        Assert.True(ToolApprovalRules.AllowsAlwaysApproval("git", json));
        Assert.Equal("git log", ToolApprovalRules.BuildApprovalKey("git", json));
    }

    [Fact]
    public void UnreadableBranchArgumentsAreTheOneCaseWhereAlwaysAllowStaysVisible()
    {
        // Every other unreadable-argument case hides the button, but the git_branch branch tests
        // `tokens is null || !IsBranchWrite(tokens)` and short-circuits on the null. Harmless: the same
        // null makes RequiresApproval false, so no dialog opens and nothing is ever cached. Pinned so a
        // future tightening of that branch is a deliberate change rather than a silent one.
        Assert.False(ToolApprovalRules.RequiresApproval("git_branch", "{\"arguments\":\"\\\"\"}", NoConfirmationList));
        Assert.True(ToolApprovalRules.AllowsAlwaysApproval("git_branch", "{\"arguments\":\"\\\"\"}"));
    }

    [Theory]
    [InlineData("git_commit", "-m \"release notes\"", "Command: git commit -m \"release notes\"")]
    [InlineData("git_push", "origin main", "Command: git push origin main")]
    public void PreviewNamesTheRemainingWriteCommands(string name, string argument, string expected)
        => Assert.Equal(expected, ToolApprovalRules.BuildToolPreview(name, argument));

    [Fact]
    public void NonGitToolsOffTheConfirmationListNeverNeedApproval()
    {
        // The trailing return in RequiresApproval: a tool that is neither git nor listed is always
        // auto-approved, because its own handler is what enforces its limits.
        Assert.False(ToolApprovalRules.RequiresApproval("filesystem_write", "{\"path\":\"a.txt\"}", NoConfirmationList));
        Assert.False(ToolApprovalRules.RequiresApproval("build", "{\"tool\":\"dotnet\"}", NoConfirmationList));
    }

    [Theory]
    [InlineData("sourcecraft__GetIssue", true)]
    [InlineData("filesystem", false)]
    [InlineData("git__status", true)]
    public void ExternalToolsRequireApprovalUnlessThePolicyTurnsItOff(string name, bool expected)
    {
        // The name is not in any static list, so the verdict has to come from the separator alone.
        Assert.Equal(expected, ToolApprovalRules.RequiresApproval(name, "{}", NoConfirmationList));
        Assert.Equal(expected, ToolApprovalRules.RequiresApproval(name, "{}", NoConfirmationList, requireApprovalForExternalTools: true));
        Assert.False(ToolApprovalRules.RequiresApproval(name, "{}", NoConfirmationList, requireApprovalForExternalTools: false));
    }

    [Fact]
    public void ExternalToolApprovalIsCachedPerServerNotPerTool()
    {
        Assert.Equal("mcp sourcecraft", ToolApprovalRules.BuildApprovalKey("sourcecraft__GetIssue", "{\"id\":1}"));
        Assert.Equal(ToolApprovalRules.BuildApprovalKey("sourcecraft__GetIssue", "{}"), ToolApprovalRules.BuildApprovalKey("sourcecraft__ListRuns", "{}"));
        Assert.True(ToolApprovalRules.AllowsAlwaysApproval("sourcecraft__GetIssue", "{}"));
    }

    [Fact]
    public void ExternalToolPreviewNamesTheServerAndKeepsTheArgument()
    {
        Assert.Equal("MCP: sourcecraft__GetIssue" + Environment.NewLine + "Argument: {\"id\":1}",
            ToolApprovalRules.BuildToolPreview("sourcecraft__GetIssue", "{\"id\":1}"));

        // A server may name a tool "git__status": it must not be read as the built-in git tool.
        Assert.StartsWith("MCP: git__status", ToolApprovalRules.BuildToolPreview("git__status", "{}"), StringComparison.Ordinal);
        Assert.Equal("mcp git", ToolApprovalRules.BuildApprovalKey("git__status", "{}"));
    }

    [Fact]
    public void KnownAsymmetryGenericGitOutputIsGuardedByPathWhileNamedGitToolsAskFirst()
    {
        // A named read-only git tool promises not to write, so --output is a broken promise and must be
        // confirmed. The generic git tool is documented as "execute an allowed git command directly", so
        // its --output is not classified as a write: it is instead confined by GitCommandPolicy
        // ValidateOutputOptions, which RunGitCommandAsync calls before spawning git. The practical effect
        // is that `git diff --output=x.txt` writes x.txt inside the allowed directories without a prompt,
        // while `git_diff --output=x.txt` prompts. Escape is impossible either way; only the prompt
        // differs. If the generic branch ever gains the ContainsOutputOption check, update this test.
        Assert.True(ToolApprovalRules.RequiresApproval("git_diff", "{\"arguments\":\"--output=x.txt\"}", NoConfirmationList));
        Assert.False(ToolApprovalRules.RequiresApproval("git", "{\"arguments\":\"diff --output=x.txt\"}", NoConfirmationList));
        Assert.False(ToolApprovalRules.RequiresApproval("git", "{\"arguments\":\"status --output=x.txt\"}", NoConfirmationList));

        // The always-allow cache keeps the same shape: the named tool loses the button, the generic one
        // keeps it, and both group under a key that does not mention the output file.
        Assert.False(ToolApprovalRules.AllowsAlwaysApproval("git_diff", "{\"arguments\":\"--output=x.txt\"}"));
        Assert.True(ToolApprovalRules.AllowsAlwaysApproval("git", "{\"arguments\":\"diff --output=x.txt\"}"));
        Assert.Equal("git_diff", ToolApprovalRules.BuildApprovalKey("git_diff", "{\"arguments\":\"--output=x.txt\"}"));
        Assert.Equal("git diff", ToolApprovalRules.BuildApprovalKey("git", "{\"arguments\":\"diff --output=x.txt\"}"));
    }
}
