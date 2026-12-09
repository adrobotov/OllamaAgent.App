using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The seams added for testability: a tool that decides to start a process hands the exact executable and
/// arguments to <see cref="IProcessRunner"/>, and a filesystem tool hands its raw argument to
/// <see cref="IFileSystemService"/>. Both are asserted on the recorded call instead of on a real side effect,
/// which is what lets these cases run without spawning a process or writing a file.
/// </summary>
public sealed class ToolSeamTests
{
    [Fact]
    public async Task CommandToolPassesTheResolvedExecutableAndItsArgumentsToTheRunner()
    {
        var runner = new RecordingProcessRunner();
        var tools = new AgentTools(
            policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"]) { WorkingDirectory = null },
            approval: new AlwaysApproval(),
            processRunner: runner);

        var result = await tools.ExecuteAsync("command", "dotnet --version");

        Assert.True(result.Success);
        Assert.NotNull(runner.Call);
        Assert.Equal("dotnet", Path.GetFileNameWithoutExtension(runner.Call.Value.Executable));
        Assert.Equal(["--version"], runner.Call.Value.Arguments);
    }

    [Fact]
    public async Task ProjectTestPassesDotnetTestWithTheProjectPathToTheRunner()
    {
        // Not the temp directory: on macOS it resolves through the /var -> /private/var symlink, so the
        // path the guard hands to the runner is the resolved one and would never equal the literal path
        // this test created. A directory next to the test assembly has no reparse point in it.
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"tool-seam-{Guid.NewGuid():N}"));
        try
        {
            var project = Path.Combine(directory.FullName, "Sample.csproj");
            await File.WriteAllTextAsync(project, "<Project />");
            var runner = new RecordingProcessRunner();
            var tools = new AgentTools(
                approval: new AlwaysApproval(),
                policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName },
                processRunner: runner);

            var result = await tools.ExecuteAsync("project_test", """{"path":"Sample.csproj"}""");

            Assert.True(result.Success);
            Assert.NotNull(runner.Call);
            Assert.Equal("dotnet", Path.GetFileNameWithoutExtension(runner.Call.Value.Executable));
            Assert.Equal(["test", project, "--no-restore"], runner.Call.Value.Arguments);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("filesystem", "{\"path\":\"notes.txt\"}", "list-or-read")]
    [InlineData("file_read", "{\"path\":\"notes.txt\"}", "read")]
    [InlineData("filesystem_write", "{\"path\":\"notes.txt\",\"content\":\"body\"}", "write")]
    [InlineData("file_write", "{\"path\":\"notes.txt\",\"content\":\"body\"}", "write")]
    [InlineData("filesystem_mkdir", "{\"path\":\"nested\"}", "mkdir")]
    public async Task FilesystemToolsHandTheirRawArgumentToTheMatchingServiceOperation(string toolName, string argument, string operation)
    {
        // Parsing belongs to the service, so a tool that pre-parsed the argument here would silently diverge
        // from it; the argument must arrive untouched.
        var filesystem = new RecordingFileSystemService();
        var tools = new AgentTools(approval: new AlwaysApproval(), filesystem: filesystem);

        var result = await tools.ExecuteAsync(toolName, argument);

        Assert.True(result.Success);
        Assert.Equal(operation, filesystem.Operation);
        Assert.Equal(argument, filesystem.ReceivedArgument);
    }

    [Fact]
    public async Task FilesystemToolReportsTheServiceResultUnchanged()
    {
        var filesystem = new RecordingFileSystemService { Response = new ToolResult(false, "disk is full") };
        var tools = new AgentTools(approval: new AlwaysApproval(), filesystem: filesystem);

        var result = await tools.ExecuteAsync("filesystem_write", "{\"path\":\"a.txt\",\"content\":\"x\"}");

        Assert.False(result.Success);
        Assert.Equal("disk is full", result.Output);
    }

    private sealed class RecordingProcessRunner : IProcessRunner
    {
        public (string Executable, IReadOnlyList<string> Arguments)? Call { get; private set; }

        public Task<ToolResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Call = (executable, arguments);
            return Task.FromResult(new ToolResult(true, "recorded"));
        }
    }

    private sealed class RecordingFileSystemService : IFileSystemService
    {
        public ToolResult Response { get; init; } = new(true, "recorded");

        public string? Operation { get; private set; }

        public string? ReceivedArgument { get; private set; }

        public Task<ToolResult> ListOrReadAsync(string argument, CancellationToken cancellationToken) => Record("list-or-read", argument);

        public Task<ToolResult> ReadAsync(string argument, CancellationToken cancellationToken) => Record("read", argument);

        public Task<ToolResult> WriteAsync(string argument, CancellationToken cancellationToken) => Record("write", argument);

        public Task<ToolResult> MakeDirectoryAsync(string argument, CancellationToken cancellationToken) => Record("mkdir", argument);

        private Task<ToolResult> Record(string operation, string argument)
        {
            Operation = operation;
            ReceivedArgument = argument;
            return Task.FromResult(Response);
        }
    }

    private sealed class AlwaysApproval : IToolApproval
    {
        public Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
            => Task.FromResult(true);
    }
}
