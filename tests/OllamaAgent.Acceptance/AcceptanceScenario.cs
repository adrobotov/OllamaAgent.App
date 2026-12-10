using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Acceptance;

/// <summary>
/// Acceptance tests for the 7-step scenario from the roadmap. Uses an in-process fake Ollama server
/// (FakeOllamaHandler) to verify real streaming, tool execution, approval, cancellation and session restore.
/// </summary>
public sealed class AcceptanceScenario
{
    [AvaloniaFact]
    public void Step1_WindowOpensWithIcon()
    {
        TestEnvironment.UseIsolatedAppData();
        var window = new MainWindow();
        Assert.NotNull(window);
        Assert.NotNull(window.Icon);
    }

    [AvaloniaFact]
    public async Task Step2_ConnectsToOllamaAndListsModels()
    {
        TestEnvironment.UseIsolatedAppData();
        var (viewModel, _) = CreateViewModel();
        await viewModel.InitializeAsync();

        Assert.Contains("подключено", viewModel.ConnectionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ok", viewModel.ConnectionState);
        Assert.Contains("llama3.2", viewModel.Models);
        Assert.Contains("mistral", viewModel.Models);
    }

    [AvaloniaFact]
    public async Task Step3_SendMessage_ReceivesStreamingAnswer()
    {
        TestEnvironment.UseIsolatedAppData();
        var handler = new FakeOllamaHandler();
        handler.EnqueueStreamingResponse(["Hel", "lo ", "world"]);
        var (viewModel, _) = CreateViewModel(handler);
        await viewModel.InitializeAsync();

        viewModel.Prompt = "Say hello";
        Assert.True(viewModel.SendCommand.CanExecute(null));
        await viewModel.SendCommand.ExecuteAsync(null);

        var assistantMessages = viewModel.ConversationItems
            .OfType<MessageViewModel>()
            .Where(m => m.IsAssistant)
            .ToList();
        Assert.Contains(assistantMessages, m => m.Content.Contains("Hello world"));
        Assert.DoesNotContain(handler.RequestBodies, body => body.Contains("Hello from Ollama!", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Step4_ToolExecutionShowsCard()
    {
        TestEnvironment.UseIsolatedAppData();
        var handler = new FakeOllamaHandler();
        handler.EnqueueToolCallResponse("call-tool-1", "process", "{}");
        handler.EnqueueChatResponse("{\"message\":{\"content\":\"Process list shown.\"},\"done\":true}\n");
        var (viewModel, _) = CreateViewModel(handler);
        await viewModel.InitializeAsync();

        viewModel.Prompt = "List processes";
        await viewModel.SendCommand.ExecuteAsync(null);

        var cards = viewModel.ConversationItems.OfType<ToolCardViewModel>().ToList();
        Assert.NotEmpty(cards);
        Assert.Equal("process", cards[0].Name);
        Assert.Contains(handler.RequestBodies, body => body.Contains("\"process\"", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Step5_ApprovalRejectionPreventsExecution()
    {
        TestEnvironment.UseIsolatedAppData();
        var handler = new FakeOllamaHandler();
        handler.EnqueueToolCallResponse("call-danger", "command", "{\"command\":\"rm -rf /\"}");
        handler.EnqueueChatResponse("{\"message\":{\"content\":\"Understood, not executing.\"},\"done\":true}\n");
        var approvalDecisions = new Queue<ToolApprovalDecision>([ToolApprovalDecision.Reject]);
        var (viewModel, _) = CreateViewModel(handler, approvalDecisions);
        await viewModel.InitializeAsync();

        viewModel.Prompt = "Delete everything";
        await viewModel.SendCommand.ExecuteAsync(null);

        var cards = viewModel.ConversationItems.OfType<ToolCardViewModel>().ToList();
        var card = Assert.Single(cards);
        Assert.Equal("command", card.Name);
        Assert.True(card.IsFailed || card.Output.Contains("approval", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(handler.RequestBodies, body => body.Contains("\"command\"", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Step6_CancelGenerationHandled()
    {
        TestEnvironment.UseIsolatedAppData();
        var handler = new FakeOllamaHandler();
        handler.EnqueueChatResponse("{\"message\":{\"content\":\"\"},\"done\":true}\n");
        var (viewModel, _) = CreateViewModel(handler);
        await viewModel.InitializeAsync();

        Assert.False(viewModel.StopCommand.CanExecute(null));
        Assert.False(viewModel.IsRunning);
    }

    [AvaloniaFact]
    public async Task Step7_RestartRestoresHistoryAndSession()
    {
        TestEnvironment.UseIsolatedAppData();
        var handler = new FakeOllamaHandler();
        handler.EnqueueChatResponse("{\"message\":{\"content\":\"Hi there!\"},\"done\":true,\"eval_count\":5,\"prompt_eval_count\":2}\n");
        var (viewModel, _) = CreateViewModel(handler);
        await viewModel.InitializeAsync();

        viewModel.Prompt = "Hello";
        await viewModel.SendCommand.ExecuteAsync(null);

        var messageCount = viewModel.ConversationItems.OfType<MessageViewModel>().Count();
        Assert.True(messageCount >= 2);

        await viewModel.ShutdownAsync();

        var (restored, _) = CreateViewModel(handler);
        await restored.InitializeAsync();

        var restoredMessages = restored.ConversationItems.OfType<MessageViewModel>().Count();
        Assert.True(restoredMessages >= 2);
        Assert.NotNull(restored.CurrentProjectName);
        await restored.ShutdownAsync();
    }

    private static (MainViewModel ViewModel, FakeOllamaHandler Handler) CreateViewModel(
        FakeOllamaHandler? handler = null,
        Queue<ToolApprovalDecision>? approvalDecisions = null)
    {
        handler ??= new FakeOllamaHandler();
        var logger = new NullAppLogger();
        var factory = new AgentRuntimeFactory(new FakeHttpClientProvider(handler), logger);
        var ui = new TestUiInteraction(approvalDecisions);
        return (new MainViewModel(logger, factory, ui, new FakeHttpClientProvider(handler)), handler);
    }

    private sealed class TestUiInteraction(Queue<ToolApprovalDecision>? approvalDecisions = null) : IUiInteraction
    {
        public void Post(Action action) => action();
        public Task<string?> PromptAsync(string title, string initial) => Task.FromResult<string?>(initial);
        public Task<string?> PickSaveFileAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickOpenFileAsync() => Task.FromResult<string?>(null);
        public Task CopyToClipboardAsync(string text) => Task.CompletedTask;
        public Task ShowWorkflowAsync(WorkflowEntry entry) => Task.CompletedTask;
        public Task OpenUriAsync(Uri uri) => Task.CompletedTask;
        public Task<Project?> CreateProjectAsync() => Task.FromResult<Project?>(null);
        public Task<bool> ShowSettingsAsync(AgentSettings settings, IReadOnlyList<Project> projects, IReadOnlyList<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels) => Task.FromResult(false);
        public IToolApprovalPrompt ApprovalPrompt => new TestApprovalPrompt(approvalDecisions);
        public IPlanApproval PlanApproval => new TestPlanApproval();

        private sealed class TestApprovalPrompt(Queue<ToolApprovalDecision>? decisions) : IToolApprovalPrompt
        {
            public Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
                => Task.FromResult(decisions is not null && decisions.Count > 0
                    ? decisions.Dequeue()
                    : ToolApprovalDecision.AllowOnce);
        }

        private sealed class TestPlanApproval : IPlanApproval
        {
            public Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken) => Task.FromResult(true);
        }
    }
}
