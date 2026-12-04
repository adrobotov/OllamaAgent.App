using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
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
    private readonly IToolApprovalPrompt _approvalPrompt;
    private readonly IPlanApproval _planApproval;
    private bool _closeRequested;
    private bool _sessionRestored;

    public MainWindow()
    {
        InitializeComponent();
        _logger = new FileAppLogger(AppPaths.LogPath);
        _approvalPrompt = new UiToolApproval(this);
        _planApproval = new UiPlanApproval(this);
        var httpClientProvider = new HttpClientProvider();
        _viewModel = new MainViewModel(_logger, new AgentRuntimeFactory(httpClientProvider, _logger), this, httpClientProvider);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or DirectoryNotFoundException or InvalidDataException)
        {
            _logger.Error("Application initialization failed", ex, "app");
            _viewModel.ConnectionStatus = $"Ошибка инициализации: {ex.Message}";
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
        await _viewModel.ShutdownAsync();
        Close();
    }

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public IToolApprovalPrompt ApprovalPrompt => _approvalPrompt;

    public IPlanApproval PlanApproval => _planApproval;

    public async Task<string?> PromptAsync(string title, string initial)
    {
        var input = new TextBox { Text = initial, MinWidth = 300 };
        var result = new TaskCompletionSource<string?>();
        var window = new Window
        {
            Title = title,
            Width = 420,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Avalonia.Thickness(18),
                Children = { input, new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right } }
            }
        };
        ((Button)((StackPanel)window.Content).Children[1]).Click += (_, _) => { result.TrySetResult(input.Text); window.Close(); };
        window.Closed += (_, _) => result.TrySetResult(null);
        await window.ShowDialog(this);
        return await result.Task;
    }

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

    public async Task CopyToClipboardAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(text));
        await clipboard.SetDataAsync(transfer);
    }

    public async Task ShowWorkflowAsync(WorkflowEntry entry)
    {
        var details = entry.Details ?? entry.Summary ?? entry.Status.ToString();
        var duration = entry.FinishedAt is { } finished ? $"{(finished - entry.StartedAt).TotalSeconds:F1} с" : "выполняется";
        var close = new Button { Content = "Закрыть", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = $"Workflow · {entry.Name}",
            Width = 620,
            Height = 420,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border
            {
                Padding = new Avalonia.Thickness(18),
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = $"Статус: {entry.Status} · Длительность: {duration}" },
                        new ScrollViewer { Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 320 },
                        close
                    }
                }
            }
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }

    public async Task<Project?> CreateProjectAsync()
    {
        var dialog = new ProjectWindow();
        return await dialog.ShowDialog<bool>(this) && dialog.Result is { } project ? project : null;
    }

    public Task<bool> ShowSettingsAsync(AgentSettings settings, IReadOnlyList<Project> projects, IReadOnlyList<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels)
        => new SettingsWindow(settings, AppPaths.SettingsPath, projects, toolNames, loadModels).ShowDialog<bool>(this);

    private sealed class UiToolApproval(Window owner) : IToolApprovalPrompt
    {
        public async Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
        {
            var dialog = new Window
            {
                Title = "Подтверждение операции",
                Width = 480,
                Height = 230,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = BuildContent(toolName, argument, out var allowOnce, out var alwaysAllow, out var reject)
            };

            allowOnce.Click += (_, _) => dialog.Close(ToolApprovalDecision.AllowOnce);
            alwaysAllow.Click += (_, _) => dialog.Close(ToolApprovalDecision.AlwaysAllow);
            reject.Click += (_, _) => dialog.Close(ToolApprovalDecision.Reject);
            using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close(ToolApprovalDecision.Reject)));
            return await dialog.ShowDialog<ToolApprovalDecision>(owner);
        }

        private static Control BuildContent(string toolName, string argument, out Button allowOnce, out Button alwaysAllow, out Button reject)
        {
            allowOnce = new Button { Content = "Разрешить один раз", MinWidth = 130 };
            alwaysAllow = new Button { Content = "Всегда разрешать", MinWidth = 130, IsVisible = AgentTools.AllowsAlwaysApproval(toolName, argument) };
            reject = new Button { Content = "Отклонить", MinWidth = 100 };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            buttons.Children.Add(reject); buttons.Children.Add(allowOnce); buttons.Children.Add(alwaysAllow);
            return new Border
            {
                Padding = new Avalonia.Thickness(20),
                Child = new StackPanel
                {
                    Spacing = 14,
                    Children =
                    {
                        new TextBlock { Text = $"Инструмент запрашивает выполнение: {toolName}", TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = AgentTools.BuildToolPreview(toolName, argument), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), MaxHeight = 90 },
                        new TextBlock { Text = toolName.StartsWith("git", StringComparison.OrdinalIgnoreCase) || toolName.Equals("github", StringComparison.OrdinalIgnoreCase) ? "Проверьте репозиторий и изменяемые данные перед подтверждением." : "Проверьте аргументы перед подтверждением.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#F0C477")) },
                        buttons
                    }
                }
            };
        }
    }

    private sealed class UiPlanApproval(Window owner) : IPlanApproval
    {
        public async Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken)
        {
            var allow = new Button { Content = "Выполнить план", MinWidth = 130 };
            var reject = new Button { Content = "Отклонить", MinWidth = 100 };
            var dialog = new Window
            {
                Title = "Подтверждение плана",
                Width = 560,
                Height = 360,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new Border
                {
                    Padding = new Avalonia.Thickness(20),
                    Child = new StackPanel
                    {
                        Spacing = 14,
                        Children =
                        {
                            new TextBlock { Text = "Модель подготовила последовательность действий:" },
                            new ScrollViewer { Content = new TextBlock { Text = plan.Summary, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 230 },
                            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { reject, allow } }
                        }
                    }
                }
            };
            allow.Click += (_, _) => dialog.Close(true);
            reject.Click += (_, _) => dialog.Close(false);
            using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close(false)));
            return await dialog.ShowDialog<bool>(owner);
        }
    }
}
