using OllamaAgent.App;
using System.Text.Json;

namespace OllamaAgent.Tests;

public sealed class AgentToolsFileSystemTests
{
    [Fact]
    public void AgentTools_FiltersDefinitionsByEnabledNames()
    {
        var definitions = new AgentTools().GetDefinitions(["filesystem", "process"]);

        Assert.Equal(["filesystem", "process"], definitions.Select(x => x.Function.Name));
    }

    [Fact]
    public void AgentTools_CommandDescriptionDescribesCurrentRuntimeAndSafeInvocation()
    {
        var command = new AgentTools().GetDefinitions(["command"]).Single().Function.Description;

        Assert.Contains(System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows) ? "Windows" : System.Runtime.InteropServices.RuntimeInformation.OSDescription, command);
        Assert.Contains("one command per tool call", command);
        Assert.Contains("filesystem tools", command);
    }

    [Fact]
    public async Task AgentTools_UnwrapsJsonPathArgument()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-json-");
        try
        {
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]))
                .ExecuteAsync("filesystem", $"{{\"path\":\"{directory.FullName.Replace("\\", "\\\\")}\"}}");

            Assert.True(result.Success, result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_CreatesDirectoryAndWritesFileThroughFilesystemTools()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-write-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]), approval: new RecordingApproval(true));
            var child = Path.Combine(directory.FullName, "hello-world");
            var makeDirectory = await tool.ExecuteAsync("filesystem_mkdir", JsonSerializer.Serialize(new { path = child }));
            var file = Path.Combine(child, "main.go");
            var writeFile = await tool.ExecuteAsync("filesystem_write", JsonSerializer.Serialize(new { path = file, content = "package main\n" }));

            Assert.True(makeDirectory.Success, makeDirectory.Output);
            Assert.True(writeFile.Success, writeFile.Output);
            Assert.Equal("package main\n", await File.ReadAllTextAsync(file));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ReadsAndWritesTextThroughDedicatedFileTools()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "nested", "sample.txt");
        try
        {
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var write = await tools.ExecuteAsync("file_write", JsonSerializer.Serialize(new { path = file, content = "hello from file tools" }));
            var read = await tools.ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = file }));

            Assert.True(write.Success, write.Output);
            Assert.True(read.Success, read.Output);
            Assert.Equal("hello from file tools", read.Output);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentTools_FileReadRejectsPathsOutsideAllowedDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(Path.GetTempPath(), "outside.txt");
        try
        {
            await File.WriteAllTextAsync(outside, "secret");
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root], UnrestrictedTools: false))
                .ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = outside }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(outside);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsFilesystemWriteOutsideAllowedDirectory()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-write-");
        try
        {
            var outside = Path.Combine(Path.GetTempPath(), $"ollama-agent-outside-{Guid.NewGuid():N}.txt");
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName], UnrestrictedTools: false), approval: new RecordingApproval(true))
                .ExecuteAsync("filesystem_write", JsonSerializer.Serialize(new { path = outside, content = "blocked" }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(outside));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_TruncatesFileRead()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-file-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(path, new string('a', 100_000));
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()], MaxOutputLength: 8));

            var result = await tool.ExecuteAsync("filesystem", path);

            Assert.True(result.Success);
            Assert.Equal("aaaaaaaa" + Environment.NewLine + "[output truncated]", result.Output);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentTools_RejectsPathOutsideAllowedDirectories()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Environment.CurrentDirectory], UnrestrictedTools: false));

        var result = await tool.ExecuteAsync("filesystem", Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..")));

        Assert.False(result.Success);
        Assert.Contains("outside", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_DefaultsFilesystemToCurrentDirectory()
    {
        var outside = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, ".."));

        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: false)).ExecuteAsync("filesystem", outside);

        Assert.False(result.Success);
        Assert.Contains("outside", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_ResolvesRelativeFilesystemPathFromWorkingDirectory()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-working-");
        var child = Directory.CreateDirectory(Path.Combine(root.FullName, "list"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(child.FullName, "marker.txt"), "marker");
            var policy = new ToolPolicy(AllowedDirectories: [root.FullName]) { WorkingDirectory = root.FullName };
            var result = await new AgentTools(policy: policy).ExecuteAsync("filesystem", "list");

            Assert.True(result.Success);
            Assert.Contains(Path.Combine(child.FullName, "marker.txt"), result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsEmptyFilesystemArgument()
    {
        var result = await new AgentTools().ExecuteAsync("filesystem", " ");

        Assert.False(result.Success);
        Assert.Contains("argument", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsFilesystemReparsePointEscape()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-outside-");
        var link = Path.Combine(root.FullName, "link");
        try
        {
            try { Directory.CreateSymbolicLink(link, outside.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root.FullName], UnrestrictedTools: false))
                .ExecuteAsync("filesystem", link);

            Assert.False(result.Success);
            Assert.Contains("symbolic", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            root.Delete(true);
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_AllowsFileAccessThroughSymlinkedAllowedDirectory()
    {
        var real = Directory.CreateTempSubdirectory("ollama-agent-real-");
        var link = Path.Combine(Path.GetTempPath(), $"ollama-agent-link-{Guid.NewGuid():N}");
        try
        {
            try { Directory.CreateSymbolicLink(link, real.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var file = Path.Combine(link, "sample.txt");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [link], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var write = await tools.ExecuteAsync("file_write", JsonSerializer.Serialize(new { path = file, content = "through symlink" }));
            var read = await tools.ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = file }));

            Assert.True(write.Success, write.Output);
            Assert.True(read.Success, read.Output);
            Assert.Equal("through symlink", read.Output);
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            real.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_CanReadCurrentFileSystem()
    {
        var result = await new AgentTools().ExecuteAsync("filesystem", Environment.CurrentDirectory);
        Assert.True(result.Success);
    }

    [Theory]
    [InlineData("file_write")]
    [InlineData("filesystem_write")]
    [InlineData("build")]
    [InlineData("command")]
    [InlineData("terminal")]
    public async Task AgentTools_DangerousToolsRequireApprovalByDefault(string toolName)
    {
        var result = await new AgentTools().ExecuteAsync(toolName, "{}");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
    }
}
