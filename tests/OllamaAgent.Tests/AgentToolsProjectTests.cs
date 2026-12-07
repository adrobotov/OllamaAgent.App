using OllamaAgent.App;
using System.Text.Json;
using System.Text;

namespace OllamaAgent.Tests;

public sealed class AgentToolsProjectTests
{
    [Fact]
    public async Task AgentTools_ProjectAnalyzerReturnsBoundedProjectStructureWithoutExecution()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-project-" + Guid.NewGuid().ToString("N")));
        directory.Create();
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "src"));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "sample.csproj"), "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup><ProjectReference Include=\"src/Library.csproj\" /></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "src", "Program.cs"), "class Program {}");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_analyzer", "");

            Assert.True(result.Success, result.Output);
            Assert.Contains("sample.csproj", result.Output);
            Assert.Contains("TargetFramework=net10.0", result.Output);
            Assert.Contains("TestProject=True", result.Output);
            Assert.Contains("ProjectReference: src/Library.csproj", result.Output);
            Assert.Contains("src", result.Output);
            Assert.DoesNotContain("dotnet test", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzerHandlesDuplicatePropertiesInConditionalGroups()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-project-dup-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "sample.csproj"),
                "<Project><PropertyGroup Condition=\"'$(Configuration)'=='Debug'\"><TargetFramework>net10.0</TargetFramework></PropertyGroup><PropertyGroup Condition=\"'$(Configuration)'=='Release'\"><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_analyzer", "");

            Assert.True(result.Success, result.Output);
            Assert.Contains("TargetFramework=net10.0", result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzerRejectsDirectoryOutsidePolicy()
    {
        var allowed = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-allowed-" + Guid.NewGuid().ToString("N")));
        var outside = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-outside-" + Guid.NewGuid().ToString("N")));
        allowed.Create(); outside.Create();
        try
        {
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName]) { WorkingDirectory = allowed.FullName });
            var result = await tools.ExecuteAsync("project_analyzer", JsonSerializer.Serialize(new { path = outside.FullName }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { allowed.Delete(true); outside.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchFindsTextAndIgnoresBinaryFiles()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-docs-" + Guid.NewGuid().ToString("N")));
        directory.Create();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "README.md"), "Local project documentation\nSecurity policy");
            await File.WriteAllBytesAsync(Path.Combine(directory.FullName, "image.bin"), Encoding.UTF8.GetBytes("Security policy"));
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"security\"}");

            Assert.True(result.Success, result.Output);
            Assert.Contains("README.md:2", result.Output);
            Assert.DoesNotContain("image.bin", result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchStopsAtFiftyMatches()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-docs-cap-");
        try
        {
            var text = string.Join(Environment.NewLine, Enumerable.Range(1, 80).Select(i => $"line {i} contains security"));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "README.md"), text);
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"security\"}");

            Assert.True(result.Success, result.Output);
            Assert.Equal(50, result.Output.Split(Environment.NewLine).Length);
            Assert.Contains("README.md:1:", result.Output);
            Assert.DoesNotContain("README.md:51:", result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchUsesTheIndexAndDropsDeletedFiles()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-docs-fts-");
        var readme = Path.Combine(directory.FullName, "README.md");
        var dbPath = Path.Combine(Path.GetTempPath(), "ollama-agent-fts-" + Guid.NewGuid().ToString("N") + ".db");
        var index = new DocumentationIndex(dbPath);
        var tools = new AgentTools(
            policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName },
            docsIndex: index);

        try
        {
            await File.WriteAllTextAsync(readme, "Local notes\nquantumfizz marker line");

            var first = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"quantumfizz\"}");
            Assert.True(first.Success, first.Output);
            Assert.Contains("README.md:2", first.Output);
            Assert.Equal(1, index.Count);

            File.Delete(readme);
            var second = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"quantumfizz\"}");
            Assert.True(second.Success, second.Output);
            Assert.Contains("No matching documentation found", second.Output);
            Assert.Equal(0, index.Count);
        }
        finally
        {
            try { index.Dispose(); } catch { }
            try { tools.Dispose(); } catch { }
            try { File.Delete(dbPath); } catch { }
            try { directory.Delete(true); } catch { }
        }
    }

    [Fact]
    public async Task AgentTools_ProjectTestRequiresApprovalBeforeExecuting()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("project_test", "{\"path\":\"OllamaAgent.slnx\"}");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("project_test", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_ProjectTestRejectsNonProjectPath()
    {
        var approval = new RecordingApproval(true);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("project_test", "{\"path\":\"README.md\"}");

        Assert.False(result.Success);
        Assert.Contains("must be a .csproj", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchDoesNotFollowDirectorySymlinks()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-docs-root-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-docs-outside-");
        var link = Path.Combine(root.FullName, "linked");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(outside.FullName, "secret.md"), "topsecret-marker");
            try { Directory.CreateSymbolicLink(link, outside.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root.FullName]) { WorkingDirectory = root.FullName });
            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"topsecret-marker\"}");

            Assert.True(result.Success, result.Output);
            Assert.DoesNotContain("topsecret-marker", result.Output);
        }
        finally
        {
            root.Delete(true);
            outside.Delete(true);
        }
    }
}
