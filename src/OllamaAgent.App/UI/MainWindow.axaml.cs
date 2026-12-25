using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using OllamaAgent.App.UI;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view over <see cref="MainViewModel"/>: it owns the window-hosted operations (dialogs, pickers,
/// clipboard, approvals) and forwards everything else to the view model through bindings.
/// </summary>
public partial class MainWindow : Window, IUiInteraction
{
    private readonly IAppLogger _logger;
    private readonly MainViewModel _viewModel;
    private readonly ServiceProvider _services;
    private readonly IToolApprovalPrompt _approvalPrompt;
    private readonly IPlanApproval _planApproval;
    private bool _closeRequested;
    private bool _sessionRestored;

    public MainWindow()
    {
        InitializeComponent();
        _approvalPrompt = new UiToolApproval(this);
        _planApproval = new UiPlanApproval(this);
        // The container is kept for the window lifetime: disposing it releases every singleton the
        // window created, so it must outlive the first service resolution.
        var services = new ServiceCollection();
        services.AddAgentServices(this);
        _services = services.BuildServiceProvider();
        _logger = _services.GetRequiredService<IAppLogger>();
        _viewModel = _services.GetRequiredService<MainViewModel>();
        DataContext = _viewModel;
        // Auto-scroll stays disabled while the saved session is being restored so the stored offset wins.
        _viewModel.ScrollToEndRequested += (_, _) => { if (_sessionRestored) MessagesScroll.ScrollToEnd(); };
        MessagesScroll.ScrollChanged += OnMessagesScrollChanged;
        AddHandler(InputElement.KeyDownEvent, PromptKeyDown, RoutingStrategies.Tunnel);
        Opened += InitializeAsync;
        Closing += OnClosing;
    }

    private async void InitializeAsync(object? sender, EventArgs e)
    {
        Opened -= InitializeAsync;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            // An async void handler has no caller to rethrow into: anything escaping here takes the
            // process down, so the filter stays wide and every startup failure ends up in the log.
            _logger.Error("Application initialization failed", ex, "app");
            _viewModel.ConnectionStatus = UiText.Format("Strings.InitializationError", "Ошибка инициализации: {0}", ex.Message);
        }

        // Wait for the first layout pass so the restored scroll offset is applied to measured content.
        Dispatcher.UIThread.Post(RestoreScrollOffset, DispatcherPriority.Loaded);
    }

    private void OnMessagesScrollChanged(object? sender, ScrollChangedEventArgs e) => _viewModel.SetScrollOffset(MessagesScroll.Offset.Y);

    private void RestoreScrollOffset()
    {
        _sessionRestored = true;
        if (_viewModel.ScrollOffset > 0)
            MessagesScroll.Offset = new Vector(0, _viewModel.ScrollOffset);
    }

    private void PromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.Source, PromptBox)) return;
        if (!KeyboardShortcuts.ShouldSendPrompt(e.Key, e.KeyModifiers)) return;
        e.Handled = true;
        if (_viewModel.SendCommand.CanExecute(null)) _viewModel.SendCommand.Execute(null);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeRequested) return;
        e.Cancel = true;
        _closeRequested = true;
        try
        {
            await _viewModel.ShutdownAsync();
        }
        catch (Exception ex)
        {
            // A session that failed to persist is recoverable on the next start; an exception leaving an
            // async void handler would abort the process instead of closing the window.
            _logger.Error("Application shutdown failed", ex, "app");
        }
        finally
        {
            // Dispose before closing so singletons (logger, HTTP provider) are released exactly once,
            // including on the path where ShutdownAsync threw.
            _services.Dispose();
            Close();
        }
    }

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public IToolApprovalPrompt ApprovalPrompt => _approvalPrompt;

    public IPlanApproval PlanApproval => _planApproval;

    public Task<string?> PromptAsync(string title, string initial) => DialogWindows.PromptAsync(this, title, initial);

    public async Task<string?> PickSaveFileAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        return files.SingleOrDefault()?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> PickImagesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif"] }]
        });
        return files.Select(x => x.TryGetLocalPath()).Where(x => x is not null).Select(x => x!).ToArray();
    }

    public async Task<IReadOnlyList<string>> PickTextFilesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Text files") { Patterns = ["*.txt", "*.md", "*.json", "*.cs", "*.xml", "*.yml", "*.yaml", "*.csv", "*.log"] }]
        });
        return files.Select(x => x.TryGetLocalPath()).Where(x => x is not null).Select(x => x!).ToArray();
    }

    public async Task CopyToClipboardAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(text));
        await clipboard.SetDataAsync(transfer);
    }

    public Task ShowWorkflowAsync(WorkflowEntry entry) => DialogWindows.ShowWorkflowAsync(this, entry);

    public async Task OpenUriAsync(Uri uri)
    {
        // A locked-down machine can have no handler for the scheme; the caller then has nothing to show
        // the user, so the failure is logged instead of surfacing as an error dialog.
        if (!await Launcher.LaunchUriAsync(uri))
            _logger.Warning($"Could not open {uri}", "ui");
    }

    public async Task<Project?> CreateProjectAsync()
    {
        var dialog = new ProjectWindow();
        return await dialog.ShowDialog<bool>(this) && dialog.Result is { } project ? project : null;
    }

    public Task<bool> ShowSettingsAsync(AgentSettings settings, IReadOnlyList<Project> projects, IReadOnlyList<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels, IReadOnlyList<McpServerConfig>? mcpServers = null, Func<IReadOnlyList<McpServerConfig>, Task>? saveMcp = null)
    {
        var window = new SettingsWindow();
        window.InitializeAsync(settings, AppPaths.SettingsPath, projects, toolNames, loadModels, mcpServers, saveMcp);
        return window.ShowDialog<bool>(this);
    }

    private sealed class UiToolApproval(Window owner) : IToolApprovalPrompt
    {
        public Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
            => DialogWindows.ConfirmToolAsync(owner, toolName, argument, cancellationToken);
    }

    private sealed class UiPlanApproval(Window owner) : IPlanApproval
    {
        public Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken)
            => DialogWindows.ConfirmPlanAsync(owner, plan, cancellationToken);
    }
}
