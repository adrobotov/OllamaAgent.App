using OllamaAgent.App;
using System.Text.Json;

namespace OllamaAgent.Tests;

public sealed class InfrastructureTests
{
    [Fact]
    public void ProductInfo_ExposesAssemblyVersion()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", ProductInfo.Version);
    }

    [Fact]
    public void FileAppLogger_WritesNdjsonEntries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-log-{Guid.NewGuid():N}.ndjson");
        try
        {
            var logger = new FileAppLogger(path);
            logger.Info("hello", "test");
            logger.Error("boom", new InvalidOperationException("bad"), "test");

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);

            using var first = JsonDocument.Parse(lines[0]);
            Assert.Equal("info", first.RootElement.GetProperty("level").GetString());
            Assert.Equal("hello", first.RootElement.GetProperty("message").GetString());
            Assert.Equal("test", first.RootElement.GetProperty("category").GetString());

            using var second = JsonDocument.Parse(lines[1]);
            Assert.Equal("error", second.RootElement.GetProperty("level").GetString());
            Assert.Contains("InvalidOperationException", second.RootElement.GetProperty("exception").GetString());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void FileAppLogger_DoesNotThrowOnInvalidPath()
    {
        var logger = new FileAppLogger(string.Empty);

        var exception = Record.Exception(() => logger.Info("message"));

        Assert.Null(exception);
    }

    [Fact]
    public void AppPaths_WorkflowPathUsesProjectConversationDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var project = Project.Create("Demo", root);

            var expected = Path.Combine(project.ConversationDirectory(AppPaths.ApplicationDirectory), "workflow.ndjson");

            Assert.Equal(expected, AppPaths.WorkflowPath(project));
            Assert.Equal(Path.Combine(AppPaths.ApplicationDirectory, "settings.json"), AppPaths.SettingsPath);
            Assert.Equal(Path.Combine(AppPaths.ApplicationDirectory, "projects.json"), AppPaths.ProjectsPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentRuntimeFactory_CreatesRuntimeWithProjectPolicy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        var outside = Path.Combine(Path.GetTempPath(), $"ollama-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        try
        {
            var project = Project.Create("Demo", root);
            var provider = new RecordingHttpClientProvider();
            var factory = new AgentRuntimeFactory(provider, NullAppLogger.Instance);

            using var runtime = factory.Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true));

            Assert.IsType<OllamaClient>(runtime.Ollama);
            Assert.NotNull(runtime.Tools);
            Assert.NotNull(runtime.Agent);
            Assert.Equal(new Uri("http://localhost:11434/"), provider.BaseAddress);
            Assert.Equal(new Uri("http://localhost:11434/"), provider.BaseAddress);
            Assert.Equal(Constants.ChatRequestTimeout, provider.Timeout);

            var result = await runtime.Tools.ExecuteAsync("filesystem", JsonSerializer.Serialize(new { path = outside }));
            Assert.False(result.Success);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task AgentRuntimeFactory_WiresProjectDocumentationIndex()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "README.md"), "indexedmarker lives here");
        try
        {
            var project = Project.Create("Indexed", root);
            var factory = new AgentRuntimeFactory(new RecordingHttpClientProvider(), NullAppLogger.Instance);

            using (var runtime = factory.Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true)))
            {
                var result = await runtime.Tools.ExecuteAsync("project_docs_search", "{\"query\":\"indexedmarker\"}");

                Assert.True(result.Success, result.Output);
                Assert.Contains("README.md:1", result.Output);
            }

            Assert.True(File.Exists(AppPaths.DocsIndexPath(project)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentRuntime_DisposeDisposesHttpClient()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var project = Project.Create("Demo", root);
            var provider = new RecordingHttpClientProvider();
            var factory = new AgentRuntimeFactory(provider, NullAppLogger.Instance);
            var runtime = factory.Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true));
            var client = provider.LastClient!;

            runtime.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetAsync("http://localhost/"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void HttpClientProvider_LimitsConnectTimeoutSoUnreachableHostsFailFast()
    {
        using var handler = HttpClientProvider.CreateHandler();

        Assert.Equal(Constants.HttpConnectTimeout, handler.ConnectTimeout);
    }

    [Fact]
    public void Constants_ExposeReasonableDefaults()
    {
        Assert.Equal(8, Constants.MaxToolCallTurns);
        Assert.Equal(100, Constants.DefaultMaxHistoryMessages);
        Assert.Equal(32_000, Constants.DefaultMaxOutputLength);
        Assert.Equal(30, Constants.DefaultCommandTimeoutSeconds);
        Assert.Equal(15, Constants.DefaultWebSearchTimeoutSeconds);
        Assert.Equal(200, Constants.MaxWorkflowEntries);
        Assert.Equal(10 * 1024 * 1024, Constants.MaxConversationFileBytes);
    }
}
