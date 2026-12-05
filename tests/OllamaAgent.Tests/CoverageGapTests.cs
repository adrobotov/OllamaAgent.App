using System.Net;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class CoverageGapTests
{
    [Fact]
    public void HttpClientProvider_CreateClient_UsesDefaults()
    {
        var provider = new HttpClientProvider();
        using var client = provider.CreateClient();
        Assert.Null(client.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(100), client.Timeout);
    }

    [Fact]
    public void HttpClientProvider_CreateClient_WithBaseAddressAndTimeout()
    {
        var provider = new HttpClientProvider();
        var baseAddress = new Uri("https://example.com");
        var timeout = TimeSpan.FromSeconds(42);
        using var client = provider.CreateClient(baseAddress, timeout);
        Assert.Equal(baseAddress, client.BaseAddress);
        Assert.Equal(timeout, client.Timeout);
    }

    [Fact]
    public void HttpClientProvider_CreateHandler_ReturnsConfiguredHandler()
    {
        using var handler = HttpClientProvider.CreateHandler();
        Assert.Equal(TimeSpan.FromMinutes(5), handler.PooledConnectionLifetime);
        Assert.Equal(DecompressionMethods.All, handler.AutomaticDecompression);
        Assert.Equal(Constants.HttpConnectTimeout, handler.ConnectTimeout);
    }

    [Fact]
    public void AppPaths_AllPaths_AreUnderApplicationDirectory()
    {
        var appDirectory = AppPaths.ApplicationDirectory;
        Assert.Contains("OllamaAgent", appDirectory);
        Assert.EndsWith("settings.json", AppPaths.SettingsPath);
        Assert.EndsWith("session.json", AppPaths.SessionPath);
        Assert.EndsWith("projects.json", AppPaths.ProjectsPath);
        Assert.EndsWith(Path.Combine("logs", "app.ndjson"), AppPaths.LogPath);
    }

    [Fact]
    public void AppPaths_WorkflowAndDocsIndexPaths_UnderConversationDirectory()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-coverage-");
        try
        {
            var project = Project.Create("Test", root.FullName);
            var workflowPath = AppPaths.WorkflowPath(project);
            var docsIndexPath = AppPaths.DocsIndexPath(project);
            Assert.EndsWith("workflow.ndjson", workflowPath);
            Assert.EndsWith("docs-index.db", docsIndexPath);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ToolCardViewModel_Apply_StartedStatus()
    {
        var card = new ToolCardViewModel(
            new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Started, DateTimeOffset.UtcNow),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask));
        Assert.Equal("Ожидание результата...", card.StatusText);
        Assert.False(card.IsCompleted);
        Assert.False(card.IsFailed);
        Assert.False(card.CanRetry);
        Assert.True(card.CanCancel);
    }

    [Fact]
    public void ToolCardViewModel_Apply_AwaitingApprovalStatus()
    {
        var card = new ToolCardViewModel(
            new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.AwaitingApproval, DateTimeOffset.UtcNow),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask));
        Assert.Equal("Ожидание подтверждения пользователя...", card.StatusText);
        Assert.True(card.CanCancel);
    }

    [Fact]
    public void ToolCardViewModel_Apply_CompletedStatus()
    {
        var card = new ToolCardViewModel(
            new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(1.5), "output", null),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask));
        Assert.Contains("Завершено", card.StatusText);
        Assert.True(card.IsCompleted);
        Assert.True(card.CanRetry);
        Assert.Equal("output", card.Output);
    }

    [Fact]
    public void ToolCardViewModel_Apply_FailedStatus()
    {
        var card = new ToolCardViewModel(
            new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Failed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(2), null, "error text"),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask));
        Assert.Contains("Ошибка", card.StatusText);
        Assert.True(card.IsFailed);
        Assert.True(card.CanRetry);
        Assert.Equal("error text", card.Output);
    }

    [Fact]
    public void ToolCardViewModel_Apply_CancelledStatus()
    {
        var card = new ToolCardViewModel(
            new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Cancelled, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(0.5), null, null),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask),
            new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask));
        Assert.Contains("Отменено", card.StatusText);
        Assert.True(card.IsCancelled);
        Assert.False(card.CanRetry);
        Assert.False(card.CanCancel);
    }

    [Fact]
    public void MessageViewModel_AllRolesAndFlags()
    {
        var copy = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var edit = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var regen = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);

        var user = new MessageViewModel(new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow), copy, edit, regen);
        Assert.True(user.IsUser);
        Assert.Equal("ВЫ", user.Header);
        Assert.False(user.HasToolName);

        var assistant = new MessageViewModel(new ChatMessage(MessageRole.Assistant, "answer", DateTimeOffset.UtcNow), copy, edit, regen);
        Assert.True(assistant.IsAssistant);
        Assert.Equal("OLLAMA", assistant.Header);

        var tool = new MessageViewModel(new ChatMessage(MessageRole.Tool, "result", DateTimeOffset.UtcNow, "tool_name"), copy, edit, regen);
        Assert.True(tool.IsTool);
        Assert.Equal("ИНСТРУМЕНТ", tool.Header);
        Assert.True(tool.HasToolName);
        Assert.Equal("РЕЗУЛЬТАТ: tool_name", tool.ToolLabel);

        var system = new MessageViewModel(new ChatMessage(MessageRole.System, "system", DateTimeOffset.UtcNow), copy, edit, regen);
        Assert.True(system.IsSystem);
        Assert.Equal("СИСТЕМА", system.Header);
    }

    [Fact]
    public void MessageViewModel_ContentAndFlagsMutable()
    {
        var copy = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var edit = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var regen = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var vm = new MessageViewModel(new ChatMessage(MessageRole.User, "initial", DateTimeOffset.UtcNow), copy, edit, regen);

        vm.Content = "updated";
        vm.CanEdit = true;
        vm.CanRegenerate = true;

        Assert.Equal("updated", vm.Content);
        Assert.True(vm.CanEdit);
        Assert.True(vm.CanRegenerate);
    }

    [Fact]
    public async Task ConversationStore_SaveAsync_WithCancellation_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConversationStore.SaveAsync("unused.json", [], cts.Token));
    }

    [Fact]
    public async Task ConversationStore_LoadAsync_MissingFile_ReturnsEmpty()
    {
        var messages = await ConversationStore.LoadAsync(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.Empty(messages);
    }

    [Fact]
    public async Task ConversationStore_ListAsync_MissingDirectory_ReturnsEmpty()
    {
        var files = await ConversationStore.ListAsync(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N")));
        Assert.Empty(files);
    }

    [Fact]
    public async Task ConversationStore_SearchAsync_BlankQuery_ReturnsAll()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-search-blank-");
        try
        {
            await ConversationStore.SaveAsync(Path.Combine(root.FullName, "a.json"), [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow)]);
            await ConversationStore.SaveAsync(Path.Combine(root.FullName, "b.json"), [new ChatMessage(MessageRole.User, "world", DateTimeOffset.UtcNow)]);
            var results = await ConversationStore.SearchAsync(root.FullName, "   ");
            Assert.Equal(2, results.Count);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_GetDisplayNameAsync_TruncatesLongText()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-display-truncate-");
        try
        {
            var longText = new string('x', Constants.MaxDisplayNameLength + 50);
            await ConversationStore.SaveAsync(Path.Combine(root.FullName, "long.json"), [new ChatMessage(MessageRole.User, longText, DateTimeOffset.UtcNow)]);
            var name = await ConversationStore.GetDisplayNameAsync(Path.Combine(root.FullName, "long.json"));
            Assert.EndsWith("...", name);
            Assert.True(name.Length <= Constants.MaxDisplayNameTruncatedLength + 3);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_UpdateTitleAsync_MissingDocument_NoOp()
    {
        await ConversationStore.UpdateTitleAsync(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N") + ".json"), "title");
    }

    [Fact]
    public async Task ConversationStore_ExportAsync_MissingSource_CreatesEmptyDocument()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-export-empty-");
        try
        {
            var destination = Path.Combine(root.FullName, "empty.json");
            await ConversationStore.ExportAsync(Path.Combine(root.FullName, "missing.json"), destination);
            var document = await ConversationStore.LoadDocumentAsync(destination);
            Assert.NotNull(document);
            Assert.Empty(document!.Messages);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_ImportAsync_MissingSource_CreatesEmptyDocument()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-import-empty-");
        try
        {
            var imported = await ConversationStore.ImportAsync(Path.Combine(root.FullName, "missing.json"), root.FullName);
            Assert.True(File.Exists(imported));
            var document = await ConversationStore.LoadDocumentAsync(imported);
            Assert.NotNull(document);
            Assert.Empty(document!.Messages);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_MigrateLegacyAsync_MissingLegacy_ReturnsFalse()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-migrate-missing-");
        try
        {
            Assert.False(await ConversationStore.MigrateLegacyAsync(Path.Combine(root.FullName, "missing.json"), Path.Combine(root.FullName, "dest.json")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_MigrateLegacyAsync_EmptyMessages_ReturnsFalse()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-migrate-empty-");
        try
        {
            var legacy = Path.Combine(root.FullName, "empty.json");
            await ConversationStore.SaveAsync(legacy, []);
            Assert.False(await ConversationStore.MigrateLegacyAsync(legacy, Path.Combine(root.FullName, "dest.json")));
        }
        finally { root.Delete(true); }
    }
}
