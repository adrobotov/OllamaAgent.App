using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class UncoveredLinesTests
{
    [Fact]
    public void AgentTools_RequiresApproval()
    {
        var tools = new AgentTools(policy: new ToolPolicy(ConfirmationRequiredTools: ["git_push"]));
        Assert.True(tools.RequiresApproval("git_push"));
        Assert.False(tools.RequiresApproval("git_status"));
    }

    [Fact]
    public void AgentTools_Definitions()
    {
        var tools = new AgentTools(policy: new ToolPolicy(EnabledTools: ["git_status", "web_search"]));
        var definitions = tools.Definitions;
        Assert.Contains(definitions, d => d.Function.Name == "git_status");
        Assert.Contains(definitions, d => d.Function.Name == "web_search");
    }

    [Fact]
    public async Task AgentTools_GitTools_Dispatch()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("git_status", "");
        Assert.NotNull(result);
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzer_UnauthorizedAccess()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("project_analyzer", "{\"path\":\"Z:\\\\nonexistent\\\\path\"}");
        Assert.False(result.Success);
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearch_Fallback()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-docs-fallback-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "README.md"), "searchable content");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root.FullName]) { WorkingDirectory = root.FullName });
            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"searchable\"}");
            Assert.True(result.Success);
            Assert.Contains("README.md", result.Output);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_GitCommand_Validation()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("git", "status");
        Assert.NotNull(result);
    }

    [Fact]
    public async Task AgentTools_GitCommand_MissingSubcommand()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("git", "{\"arguments\":\"\"}");
        Assert.False(result.Success);
    }

    [Fact]
    public async Task AgentTools_GitCommand_DisallowedSubcommand()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("git", "{\"arguments\":\"unknown-command\"}");
        Assert.False(result.Success);
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzer_MissingDirectory()
    {
        var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()]) { WorkingDirectory = Path.GetTempPath() });
        var result = await tools.ExecuteAsync("project_analyzer", "{\"path\":\"Z:\\\\nonexistent\\\\path\"}");
        Assert.False(result.Success);
    }

    [Fact]
    public void WorkflowJournal_LoadsExistingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            File.WriteAllText(path, "{\"CallId\":\"call-1\",\"Name\":\"tool\",\"Status\":2,\"StartedAt\":\"2026-01-01T00:00:00Z\",\"FinishedAt\":\"2026-01-01T00:00:01Z\",\"Summary\":\"ok\",\"Details\":\"ok\"}\n");
            var journal = new WorkflowJournal(path);
            Assert.Single(journal.Entries);
            Assert.Equal("call-1", journal.Entries[0].CallId);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void WorkflowJournal_SkipsNonTerminalOnLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            File.WriteAllText(path, "{\"CallId\":\"call-1\",\"Name\":\"tool\",\"Status\":0,\"StartedAt\":\"2026-01-01T00:00:00Z\",\"FinishedAt\":null,\"Summary\":\"started\",\"Details\":null}\n");
            var journal = new WorkflowJournal(path);
            Assert.Empty(journal.Entries);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void WorkflowJournal_TrimsSummary()
    {
        var journal = new WorkflowJournal();
        journal.Record(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed,
            DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, "line1\r\nline2\nline3"));
        Assert.DoesNotContain("\r", journal.Entries[0].Summary);
        Assert.DoesNotContain("\n", journal.Entries[0].Summary);
    }

    [Fact]
    public async Task ConversationStore_UpdateTitleAsync_SetsTitle()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-update-title-");
        try
        {
            var path = Path.Combine(root.FullName, "dialog.json");
            await ConversationStore.SaveAsync(path, [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow)]);
            await ConversationStore.UpdateTitleAsync(path, "New Title");
            var document = await ConversationStore.LoadDocumentAsync(path);
            Assert.Equal("New Title", document!.Title);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_ListSummariesAsync_MixedFiles()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-list-summaries-");
        try
        {
            await ConversationStore.SaveAsync(Path.Combine(root.FullName, "good.json"), [new ChatMessage(MessageRole.User, "content", DateTimeOffset.UtcNow)]);
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "bad.json"), "not-json");
            var summaries = await ConversationStore.ListSummariesAsync(root.FullName);
            Assert.Single(summaries);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_SearchAsync_Cancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConversationStore.SearchAsync(Path.GetTempPath(), "query", cts.Token));
    }

    [Fact]
    public void ToolCardViewModel_Apply_AllStatuses()
    {
        var retry = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var cancel = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var card = new ToolCardViewModel(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Started, DateTimeOffset.UtcNow), retry, cancel);
        Assert.Equal("Ожидание результата...", card.StatusText);
        card.Apply(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "out", null));
        Assert.True(card.IsCompleted);
        card.Apply(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Failed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, "err"));
        Assert.True(card.IsFailed);
        card.Apply(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Cancelled, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null));
        Assert.True(card.IsCancelled);
    }

    [Fact]
    public void MessageViewModel_AllFlags()
    {
        var copy = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var edit = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var regen = new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(_ => Task.CompletedTask);
        var user = new MessageViewModel(new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow), copy, edit, regen);
        Assert.True(user.IsUser);
        Assert.Equal("ВЫ", user.Header);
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
    public void PromptViewModel_AcceptCancel()
    {
        var vm = new PromptViewModel();
        vm.Text = "initial";
        vm.Accept();
        Assert.Equal("initial", vm.Result);
        vm.Cancel();
        Assert.Null(vm.Result);
    }

    [Fact]
    public void ShellArgumentParser_ParseArguments()
    {
        var tokens = ShellArgumentParser.ParseArguments("git commit -m \"message\"");
        Assert.Contains("git", tokens);
        Assert.Contains("commit", tokens);
        Assert.Contains("-m", tokens);
        Assert.Contains("message", tokens);
    }

    [Fact]
    public void ProjectScanner_Enumerate()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-scanner-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "src"));
            File.WriteAllText(Path.Combine(root.FullName, "README.md"), "readme");
            File.WriteAllText(Path.Combine(root.FullName, "src", "code.cs"), "code");
            var entries = ProjectScanner.EnumerateProjectEntries(root.FullName, CancellationToken.None).ToList();
            Assert.Contains(entries, e => e.Contains("README.md"));
            Assert.Contains(entries, e => e.Contains("code.cs"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ProjectScanner_Analyze()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-analyze-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "sample.csproj"), "<Project></Project>");
            var result = ProjectScanner.Analyze(root.FullName, CancellationToken.None);
            Assert.NotNull(result);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectScanner_SearchDocumentation()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-search-docs-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "doc.md"), "searchable content");
            var result = await ProjectScanner.SearchDocumentationAsync(root.FullName, "searchable", 10, CancellationToken.None);
            Assert.NotNull(result);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void GitCommandPolicy_UnknownSubcommand()
    {
        Assert.False(GitCommandPolicy.IsWriteOperation("unknown", []));
    }

    [Fact]
    public void FileAppLogger_Logs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-log-{Guid.NewGuid():N}.ndjson");
        try
        {
            var logger = new FileAppLogger(path);
            logger.Error("test error", new InvalidOperationException("test"), "component");
            logger.Warning("test warning", "component");
            logger.Info("test info", "component");
            Assert.True(File.Exists(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
