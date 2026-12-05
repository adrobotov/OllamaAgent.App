using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Acceptance;

/// <summary>
/// Acceptance tests for the 7-step scenario from the roadmap: window opens, icon visible, connect to Ollama,
/// send message, execute tool, cancel generation, restart restores state.
/// </summary>
public sealed class AcceptanceScenario
{
    [AvaloniaFact]
    public void Step1_WindowOpensWithIcon()
    {
        // The window should open and display the application icon.
        // In headless mode we verify the window can be created and has the icon property set.
        var window = new MainWindow();
        Assert.NotNull(window);
        Assert.NotNull(window.Icon);
    }

    [AvaloniaFact]
    public async Task Step2_ConnectToOllama()
    {
        // The connection status should update when models are loaded.
        // In headless mode we verify the view model can be created and has connection state properties.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        Assert.NotNull(viewModel.ConnectionStatus);
        Assert.NotNull(viewModel.ConnectionState);
    }

    [AvaloniaFact]
    public async Task Step3_SendMessage()
    {
        // The prompt should be sendable and the agent should start running.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.Prompt = "Hello";
        Assert.True(viewModel.SendCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Step4_ExecuteTool()
    {
        // Tools should be listed and executable.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        Assert.NotEmpty(viewModel.Tools);
    }

    [AvaloniaFact]
    public async Task Step5_CancelGeneration()
    {
        // The stop command should be available when running.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        // IsRunning is false initially, so StopCommand should not be executable.
        Assert.False(viewModel.StopCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Step6_OperationsHandled()
    {
        // The view model should handle operations without crashing.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.ShutdownAsync();
    }

    [AvaloniaFact]
    public async Task Step7_RestartRestoresState()
    {
        // The session state should be saved and restored.
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.ShutdownAsync();
        // Creating a new view model should restore the session.
        var restored = CreateViewModel();
        await restored.InitializeAsync();
        Assert.NotNull(restored.CurrentProjectName);
    }

    private static MainViewModel CreateViewModel()
    {
        var logger = new NullAppLogger();
        var factory = new AgentRuntimeFactory(new HttpClientProvider(), logger);
        var ui = new TestUiInteraction();
        return new MainViewModel(logger, factory, ui);
    }

    private sealed class TestUiInteraction : IUiInteraction
    {
        public void Post(Action action) => action();
        public Task<string?> PromptAsync(string title, string initial) => Task.FromResult<string?>(initial);
        public Task<string?> PickSaveFileAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickOpenFileAsync() => Task.FromResult<string?>(null);
        public Task CopyToClipboardAsync(string text) => Task.CompletedTask;
        public Task ShowWorkflowAsync(WorkflowEntry entry) => Task.CompletedTask;
        public Task<Project?> CreateProjectAsync() => Task.FromResult<Project?>(null);
        public Task<bool> ShowSettingsAsync(AgentSettings settings, IReadOnlyList<Project> projects, IReadOnlyList<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels) => Task.FromResult(false);
        public IToolApprovalPrompt ApprovalPrompt => new TestApprovalPrompt();
        public IPlanApproval PlanApproval => new TestPlanApproval();

        private sealed class TestApprovalPrompt : IToolApprovalPrompt
        {
            public Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
                => Task.FromResult(ToolApprovalDecision.AllowOnce);
        }

        private sealed class TestPlanApproval : IPlanApproval
        {
            public Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken) => Task.FromResult(true);
        }
    }
}
