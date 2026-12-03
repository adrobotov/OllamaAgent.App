using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentToolsWebTests
{
    [Fact]
    public void AgentTools_ExposesCrossPlatformCapabilities()
    {
        var names = new AgentTools().Names;
        Assert.Contains("filesystem", names);
        Assert.Contains("process", names);
        Assert.Contains("terminal", names);
        Assert.Contains("git", names);
        Assert.Contains("github", names);
        Assert.Contains("git_status", names);
        Assert.Contains("git_commit", names);
        Assert.Contains("web_search", names);
        Assert.Contains("toolchain", names);
        Assert.Contains("build", names);
        Assert.Contains("file_read", names);
        Assert.Contains("file_write", names);
        Assert.Contains("project_analyzer", names);
        Assert.Contains("project_docs_search", names);
        Assert.Contains("project_test", names);
    }

    [Fact]
    public async Task AgentTools_WebSearchHonorsCancellation()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(5))) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromSeconds(10), policy: new ToolPolicy(AllowNetwork: true));
        using var cancellation = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await tool.ExecuteAsync("web_search", "test", cancellation.Token));
    }

    [Fact]
    public async Task AgentTools_WebSearchHasTimeoutAndLimitedCleanOutput()
    {
        var body = "{\"RelatedTopics\":[{\"Text\":\"<b>" + new string('x', 100) + "</b>\"}]}";
        using var http = new HttpClient(new DelayedHandler(TimeSpan.Zero, body)) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromMilliseconds(100), policy: new ToolPolicy(MaxOutputLength: 20, AllowNetwork: true));

        var result = await tool.ExecuteAsync("web_search", "test");

        Assert.True(result.Success);
        Assert.DoesNotContain("<b>", result.Output);
        Assert.Contains("Untrusted external content", result.Output);
        Assert.Contains("output truncated", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_WebSearchReturnsTimeoutFailure()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(2))) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromMilliseconds(20), policy: new ToolPolicy(AllowNetwork: true));

        var result = await tool.ExecuteAsync("web_search", "test");

        Assert.False(result.Success);
        Assert.Contains("cancel", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_WebSearchRequiresExplicitNetworkPermission()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowNetwork: false));

        var result = await tool.ExecuteAsync("web_search", "security test");

        Assert.False(result.Success);
        Assert.Contains("network", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_SearchHandlesResponseWithoutRelatedTopics()
    {
        using var http = new HttpClient(new StubHandler("{\"AbstractText\":\"A useful result\"}"));
        var result = await new AgentTools(http, policy: new ToolPolicy(AllowNetwork: true)).ExecuteAsync("web_search", "test");

        Assert.True(result.Success);
        Assert.Contains("Untrusted external content", result.Output);
        Assert.Contains("A useful result", result.Output);
    }

    [Fact]
    public void AgentTools_DefinitionsExposeTypedSchemas()
    {
        var tools = new AgentTools();

        var fileWrite = tools.GetDefinitions(["file_write"]).Single().Function.Parameters;
        Assert.Equal(["path", "content"], fileWrite.Required);
        Assert.Contains("path", fileWrite.Properties.Keys);
        Assert.Contains("content", fileWrite.Properties.Keys);
        Assert.DoesNotContain("argument", fileWrite.Properties.Keys);

        var webSearch = tools.GetDefinitions(["web_search"]).Single().Function.Parameters;
        Assert.Equal(["query"], webSearch.Required);
        Assert.Contains("query", webSearch.Properties.Keys);
    }
}
