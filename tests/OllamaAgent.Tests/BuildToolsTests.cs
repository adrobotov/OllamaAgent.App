using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// Branches of the process-starting tools that the happy-path tests in <c>AgentTests</c> never reach:
/// the empty and path-qualified command forms, the non-JSON toolchain argument and the three distinct
/// ways a build request can be malformed. None of these may spawn a process, so every case here is
/// asserted on the rejection text rather than on exit codes.
/// </summary>
public sealed class BuildToolsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("""{"command":"   "}""")]
    public async Task EmptyCommandLineIsRefusedBeforeParsing(string argument)
    {
        var tools = new AgentTools(policy: new ToolPolicy(UnrestrictedTools: true), approval: new AlwaysApproval());

        var result = await tools.ExecuteAsync("command", argument);

        Assert.False(result.Success);
        Assert.Equal("Command is not allowed: empty command", result.Output);
    }

    [Fact]
    public async Task AllowlistedPrefixContainingAPathSeparatorIsStillRefused()
    {
        // The allowlist is matched as a whole token, so "./dotnet" can be admitted by the list and still
        // have to be rejected afterwards: a token that names a file bypasses the PATH-only rule.
        var tools = new AgentTools(
            approval: new AlwaysApproval(),
            policy: new ToolPolicy(AllowedCommandPrefixes: ["./dotnet"]) { WorkingDirectory = null });

        var result = await tools.ExecuteAsync("command", "./dotnet --version");

        Assert.False(result.Success);
        Assert.Equal("Command is not allowed: ./dotnet --version", result.Output);
    }

    [Fact]
    public async Task ToolchainAcceptsABareToolNameInsteadOfJson()
    {
        // The model emits "cl" as often as {"tool":"cl"}; the catch treats the plain form as the name.
        // "cl" is an MSVC compiler, so it cannot exist on the Linux PR runner and is absent from a plain
        // Windows shell too, which makes the not-found message deterministic on every target.
        var tools = new AgentTools();

        var result = await tools.ExecuteAsync("toolchain", "cl");

        Assert.False(result.Success);
        Assert.Equal("Tool is not available on PATH: cl", result.Output);
    }

    [Fact]
    public async Task ToolchainRefusesAKnownNameThatIsNotAnExecutable()
    {
        var tools = new AgentTools();

        var result = await tools.ExecuteAsync("toolchain", """{"tool":"not-a-compiler"}""");

        Assert.False(result.Success);
        Assert.Equal("Tool is not allowed: not-a-compiler", result.Output);
    }

    [Theory]
    [InlineData("not json at all", "Build requires JSON with string properties 'tool' and optional 'arguments'.")]
    [InlineData("""{"arguments":"build"}""", "Build requires JSON with string property 'tool'.")]
    [InlineData("""{"tool":"dotnet","arguments":"\"unclosed"}""", "Command contains an unclosed quote")]
    public async Task MalformedBuildRequestReportsTheReasonItCannotBeRead(string argument, string expected)
    {
        // Three different failures, three different messages: a caller that cannot tell "wrong shape",
        // "missing field" and "unparseable arguments" apart cannot fix the request.
        var tools = new AgentTools(approval: new AlwaysApproval());

        var result = await tools.ExecuteAsync("build", argument);

        Assert.False(result.Success);
        Assert.Contains(expected, result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProjectTestRefusesAnArgumentWithoutAPath()
    {
        var tools = new AgentTools(approval: new AlwaysApproval());

        var result = await tools.ExecuteAsync("project_test", "README.md");

        Assert.False(result.Success);
        Assert.Equal("Project test requires JSON with string property 'path'.", result.Output);
    }

    [Fact]
    public async Task ProjectTestRefusesAMissingProjectFileBeforeStartingDotnet()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-build-tools-");
        try
        {
            var tools = new AgentTools(
                approval: new AlwaysApproval(),
                policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_test", """{"path":"Absent.csproj"}""");

            Assert.False(result.Success);
            Assert.StartsWith("Project or solution file not found:", result.Output, StringComparison.Ordinal);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task ProjectTestHandsAProjectThatExistsToTheDotnetRunner()
    {
        // The only ProjectTestAsync branch left is the one that reaches dotnet. An unparseable project file
        // still gets there, and dotnet fails fast on it, so the test proves the call was made without
        // paying for a real test run.
        var directory = Directory.CreateTempSubdirectory("ollama-build-tools-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Broken.csproj"), "<Project ThisIsNotXml");
            var tools = new AgentTools(
                commandTimeout: TimeSpan.FromMinutes(2),
                approval: new AlwaysApproval(),
                policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_test", """{"path":"Broken.csproj"}""");

            Assert.False(result.Success);
            Assert.Contains("Broken.csproj", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { directory.Delete(true); }
    }

    private sealed class AlwaysApproval : IToolApproval
    {
        public Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
            => Task.FromResult(true);
    }
}
