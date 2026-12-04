using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using System.Diagnostics;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

public partial class MainWindow : Window
{
    private readonly IAppLogger _logger;
    private readonly IAgentRuntimeFactory _runtimeFactory;
    private AgentRuntime? _runtime;
    private IOllamaClient _ollama = null!;
    private AgentTools _tools = null!;
    private AgentOrchestrator _agent = null!;
    private readonly ConversationViewModel _conversation = new();
    private readonly Dictionary<string, (TextBlock Status, Button Retry, Button Cancel, TextBlock Output)> _toolCards = [];
    private string _configuredModel = "";
    private Project _project = null!;
    private CancellationTokenSource? _activeRun;
    private TaskCompletionSource? _runCompletion;
    private int _runVersion;
    private bool _closeRequested;
    private Border? _streamingCard;
    private TextBlock? _streamingText;
    private AgentMetrics? _lastMetrics;
    private Stopwatch? _runStopwatch;
    private AgentSettings _settings = null!;
    private bool _projectSelectionReady;

    public MainWindow()
    {
        InitializeComponent();
        _logger = new FileAppLogger(AppPaths.LogPath);
        _runtimeFactory = new AgentRuntimeFactory(new HttpClientProvider(), _logger);
        ProductVersion.Text = $"Версия {ProductInfo.Version}";
        AddHandler(InputElement.KeyDownEvent, PromptKeyDown, RoutingStrategies.Tunnel);
        Opened += InitializeAsync;
        Closing += OnClosing;
    }

    private async void InitializeAsync(object? sender, EventArgs e)
    {
        Opened -= InitializeAsync;
        try
        {
            await InitializeRuntimeAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or DirectoryNotFoundException or InvalidDataException)
        {
            _logger.Error("Application initialization failed", ex, "app");
            ConnectionStatus.Text = $"Ошибка инициализации: {ex.Message}";
        }
    }

    private async Task InitializeRuntimeAsync()
    {
        var settings = (await AgentSettings.LoadAsync(SettingsPath)).Validate();
        _settings = settings;
        _configuredModel = settings.Model;
        var projectRoot = string.IsNullOrWhiteSpace(settings.WorkingDirectory) ? Environment.CurrentDirectory : settings.WorkingDirectory;
        _project = await ProjectStore.GetOrCreateDefaultAsync(ProjectsPath, projectRoot);
        var projects = await ProjectStore.LoadAsync(ProjectsPath);
        _project = projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId) ?? _project;
        await LoadProjectsAsync();
        _projectSelectionReady = true;
        _conversation.ConversationDirectory = _project.ConversationDirectory(ApplicationDirectory);
        _conversation.ConversationFilePath = Path.Combine(_conversation.ConversationDirectory, "conversation.json");
        var legacyConversationPath = Path.Combine(ApplicationDirectory, "conversation.json");
        if (_project.Name == "Default" && File.Exists(legacyConversationPath)
            && (await ConversationStore.ListAsync(_conversation.ConversationDirectory)).Count == 0)
        {
            _conversation.ConversationFilePath = ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
            await ConversationStore.MigrateLegacyAsync(legacyConversationPath, _conversation.ConversationFilePath, _project.Id);
        }
        if (!File.Exists(_conversation.ConversationFilePath))
        {
            var existingConversations = await ConversationStore.ListAsync(_conversation.ConversationDirectory);
            _conversation.ConversationFilePath = existingConversations.Count > 0
                ? existingConversations
                    .Select(name => Path.Combine(_conversation.ConversationDirectory, name))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .First()
                : ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
        }
        CurrentProjectName.Text = _project.Name;
        CurrentProjectPath.Text = _project.RootPath;
        _runtime?.Dispose();
        _runtime = _runtimeFactory.Create(
            settings,
            _project,
            new ToolApprovalPolicy(new UiToolApproval(this)),
            new UiPlanApproval(this));
        _ollama = _runtime.Ollama;
        _tools = _runtime.Tools;
        _agent = _runtime.Agent;
        _agent.PlanningMode = PlanningModeBox.IsChecked == true;
        WireAgentEvents();
        UpdateToolsList();
        _conversation.CreatedAt = DateTimeOffset.Now;
        IReadOnlyList<ChatMessage> savedMessages = [];
        try
        {
            var document = await ConversationStore.LoadDocumentAsync(_conversation.ConversationFilePath);
            if (document is not null)
            {
                _conversation.CreatedAt = document.CreatedAt;
                _conversation.Title = document.Title;
                savedMessages = document.Messages;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Restore conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось восстановить разговор: {ex.Message}";
            _conversation.ConversationFilePath = ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
            _conversation.CreatedAt = DateTimeOffset.Now;
            _conversation.Title = null;
        }
        if (savedMessages.Count == 0)
            await AddMessageAsync(new(MessageRole.Assistant, "Здравствуйте! Я локальный агент Ollama.\n\nЯ умею работать с файлами, процессами, терминалом, Git/GitHub и веб-поиском. Поддерживаются **Markdown**, таблицы и формулы $E=mc^2$.", DateTimeOffset.Now));
        else foreach (var message in savedMessages) await AddMessageAsync(message, persist: false);
        await LoadConversationListAsync();
        _ = LoadModelsAsync();
    }

    private async void Send(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        var text = PromptBox.Text?.Trim(); if (string.IsNullOrEmpty(text)) return;
        PromptBox.Text = "";
        await AddMessageAsync(new(MessageRole.User, text, DateTimeOffset.Now));
        await RunPromptAsync();
    }

    private async Task RunPromptAsync()
    {
        _agent.PlanningMode = PlanningModeBox.IsChecked == true;
        try
        {
            var enabledTools = ToolsList.Items.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => x.Tag?.ToString() ?? "").ToArray();
            var answer = await ExecuteAgentRunAsync(cancellationToken =>
                _agent.RunAsync(ModelBox.SelectedItem as string ?? "llama3.2", _conversation.History, enabledTools, cancellationToken));
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
        }
        catch (OperationCanceledException)
        {
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Tool, "Генерация остановлена.", DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            _logger.Error("Agent run failed", ex, "ui");
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Tool, $"Ошибка агента: {ex.Message}", DateTimeOffset.Now));
        }
    }

    private async Task<string> ExecuteAgentRunAsync(Func<CancellationToken, Task<string>> operation)
    {
        using var runCancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var version = ++_runVersion;
        _activeRun = runCancellation;
        _runCompletion = completion;
        _lastMetrics = null;
        _runStopwatch = Stopwatch.StartNew();
        RunDurationStatus.Text = "Выполняется · 0,0 с";
        StopButton.IsEnabled = true;

        // Events are subscribed per run and gated by the run version, so a callback queued by a cancelled or
        // superseded run can never touch the conversation that replaced it (for example after a project
        // switch). The workflow journal keeps its own persistent subscription in WireAgentEvents.
        var agent = _agent;
        EventHandler<AgentRunState> onState = (_, state) => Post(version, () => UpdateAgentState(state));
        EventHandler<ChatMessage> onMessage = (_, message) => Post(version, async () => await AddMessageAsync(message, addToHistory: false));
        EventHandler<ToolExecutionEvent> onTool = (_, execution) => Post(version, () => UpdateToolCard(execution));
        EventHandler<string> onDelta = (_, delta) => Post(version, () => AppendStreamingDelta(delta));
        EventHandler<AgentMetrics> onMetrics = (_, metrics) => Post(version, () => UpdateMetrics(metrics));
        agent.StateChanged += onState;
        agent.MessageAdded += onMessage;
        agent.ToolExecutionChanged += onTool;
        agent.ContentDelta += onDelta;
        agent.MetricsChanged += onMetrics;
        try
        {
            return await operation(runCancellation.Token);
        }
        finally
        {
            agent.StateChanged -= onState;
            agent.MessageAdded -= onMessage;
            agent.ToolExecutionChanged -= onTool;
            agent.ContentDelta -= onDelta;
            agent.MetricsChanged -= onMetrics;
            _runStopwatch?.Stop();
            var elapsed = _runStopwatch?.Elapsed.TotalSeconds ?? 0;
            RunDurationStatus.Text = _lastMetrics is { } metrics
                ? $"Завершено · {elapsed:F1} с · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с"
                : $"Завершено · {elapsed:F1} с";
            if (ReferenceEquals(_activeRun, runCancellation)) _activeRun = null;
            if (ReferenceEquals(_runCompletion, completion)) _runCompletion = null;
            _runStopwatch = null;
            StopButton.IsEnabled = false;
            completion.TrySetResult();
        }
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread only while <paramref name="version"/> is still the current run.</summary>
    private void Post(int version, Action action)
        => Dispatcher.UIThread.Post(() => { if (version == _runVersion && _activeRun is not null) action(); });

    private void AppendStreamingDelta(string delta)
    {
        if (string.IsNullOrEmpty(delta)) return;
        if (_streamingCard is null)
        {
            _streamingText = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C8D6E5"), FontFamily = new FontFamily("Consolas") };
            _streamingCard = new Border
            {
                Background = Brush("#101D27"),
                BorderBrush = Brush("#3A594F"),
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(6),
                Padding = new Avalonia.Thickness(10),
                Margin = new Avalonia.Thickness(0, 4),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = "OLLAMA · поток", Foreground = Brush("#83E0BF"), FontWeight = FontWeight.Bold },
                        _streamingText
                    }
                }
            };
            Messages.Children.Add(_streamingCard);
        }

        _streamingText!.Text += delta;
        MessagesScroll.ScrollToEnd();
    }

    private void ResetStreamingCard()
    {
        if (_streamingCard is null) return;
        Messages.Children.Remove(_streamingCard);
        _streamingCard = null;
        _streamingText = null;
    }

    private void UpdateMetrics(AgentMetrics metrics)
    {
        _lastMetrics = metrics;
        var elapsed = _runStopwatch?.Elapsed.TotalSeconds;
        RunDurationStatus.Text = elapsed is { } seconds
            ? $"Выполняется · {seconds:F1} с · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с"
            : $"Завершено · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с";
    }

    private static double FormatTokenSpeed(AgentMetrics metrics)
        => metrics.Duration is { TotalSeconds: > 0 } duration ? metrics.CompletionTokens / duration.TotalSeconds : 0;

    private void Stop(object? sender, RoutedEventArgs e) => _activeRun?.Cancel();

    private async Task CancelActiveRunAsync()
    {
        _activeRun?.Cancel();
        var completion = _runCompletion;
        if (completion is not null) await completion.Task;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_activeRun is not null && !_closeRequested)
        {
            // Cancel the run and wait for it to unwind before disposing the runtime; otherwise the
            // HttpClient and the tools are torn down while the run still holds them.
            e.Cancel = true;
            _closeRequested = true;
            await CancelActiveRunAsync();
            Close();
            return;
        }

        _runtime?.Dispose();
    }

    private async Task AddMessageAsync(ChatMessage message, bool persist = true, bool addToHistory = true)
    {
        if (addToHistory) _conversation.History.Add(message);

        if (message.Role == MessageRole.Assistant && message.ToolCalls is { Count: > 0 } toolCalls)
        {
            foreach (var call in toolCalls)
                UpdateToolCard(new ToolExecutionEvent(call.Id, call.Name, ToolArgumentParser.GetDisplayArgument(call.Arguments), ToolExecutionStatus.Started, message.CreatedAt));

            if (string.IsNullOrWhiteSpace(message.Content))
            {
                if (persist) await SaveConversationAsync();
                Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd());
                return;
            }
        }

        if (message.Role == MessageRole.Tool && message.ToolCallId is { } toolCallId && _toolCards.ContainsKey(toolCallId))
        {
            UpdateToolCard(new ToolExecutionEvent(toolCallId, message.ToolName ?? "tool", "", ToolExecutionStatus.Completed, message.CreatedAt, message.CreatedAt, message.Content));
            if (persist) await SaveConversationAsync();
            Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd());
            return;
        }

        var card = CreateMessageCard(message);
        card.Margin = new Avalonia.Thickness(0, 4);
        Messages.Children.Add(card);
        if (persist) await SaveConversationAsync();
        Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd());
    }

    private async Task SaveConversationAsync()
    {
        try
        {
            var document = new ConversationDocument(_project.Id, _conversation.Title, _conversation.CreatedAt, DateTimeOffset.UtcNow, _conversation.History.ToArray(), ConversationStore.CurrentSchemaVersion);
            await ConversationStore.SaveDocumentAsync(_conversation.ConversationFilePath, document);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.Error("Save conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось сохранить разговор: {ex.Message}";
        }
    }

    private async Task CopyTextAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(text));
        await clipboard.SetDataAsync(transfer);
    }

    private async Task RegenerateAsync()
    {
        if (_activeRun is not null) return;
        ChatHistoryActions.PrepareRegeneration(_conversation.History);
        await RefreshMessagesAsync();
        await RunPromptAsync();
    }

    private async Task RefreshMessagesAsync()
    {
        Messages.Children.Clear();
        _toolCards.Clear();
        foreach (var message in _conversation.History.ToArray()) await AddMessageAsync(message, persist: false, addToHistory: false);
        await SaveConversationAsync();
    }

    private void PromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.Source, PromptBox)) return;
        if (!KeyboardShortcuts.ShouldSendPrompt(e.Key, e.KeyModifiers)) return;
        e.Handled = true;
        Send(sender, e);
    }
    private async void NewChat(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        try
        {
            _conversation.Reset(ConversationStore.NewConversationPath(_conversation.ConversationDirectory));
            Messages.Children.Clear(); _toolCards.Clear();
            await AddMessageAsync(new(MessageRole.Assistant, "Новый диалог готов.", DateTimeOffset.Now));
            await LoadConversationListAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.Error("New chat failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось создать диалог: {ex.Message}";
        }
    }

    private async Task LoadConversationListAsync()
    {
        try
        {
            var conversations = await ConversationStore.SearchAsync(_conversation.ConversationDirectory, ConversationSearchBox.Text);
            ConversationList.ItemsSource = conversations;
            ConversationList.SelectedItem = conversations.FirstOrDefault(item => PathsEqual(item.Path, _conversation.ConversationFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Load conversation list failed", ex, "ui");
            ConversationList.ItemsSource = Array.Empty<ConversationSummary>();
            ConnectionStatus.Text = $"Не удалось загрузить список разговоров: {ex.Message}";
        }
    }

    private void ConversationSearchChanged(object? sender, TextChangedEventArgs e) => _ = LoadConversationListAsync();

    private async void ConversationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_activeRun is not null || ConversationList.SelectedItem is not ConversationSummary summary) return;
        var path = summary.Path;
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(_conversation.ConversationDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        var version = ++_conversation.LoadVersion;
        try
        {
            var document = await ConversationStore.LoadDocumentAsync(path);
            if (version != _conversation.LoadVersion) return;
            _conversation.ConversationFilePath = path;
            _conversation.CreatedAt = document?.CreatedAt ?? DateTimeOffset.Now;
            _conversation.Title = document?.Title;
            Messages.Children.Clear(); _conversation.History.Clear();
            _toolCards.Clear();
            foreach (var message in document?.Messages ?? [])
            {
                if (version != _conversation.LoadVersion) return;
                await AddMessageAsync(message, persist: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Open conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось открыть разговор: {ex.Message}";
        }
    }

    private async void RenameConversation(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        var path = SelectedConversationPath();
        if (path is null) return;
        var name = await PromptAsync("Переименовать диалог", Path.GetFileNameWithoutExtension(path));
        if (string.IsNullOrWhiteSpace(name)) return;
        var safeName = ConversationNaming.Sanitize(name);
        if (safeName.Length == 0) return;
        var destination = ConversationStore.RenamedConversationPath(_conversation.ConversationDirectory, safeName);
        try
        {
            await ConversationStore.RenameAsync(path, destination);
            if (PathsEqual(path, _conversation.ConversationFilePath))
            {
                _conversation.ConversationFilePath = destination;
                _conversation.Title = safeName;
            }
            await ConversationStore.UpdateTitleAsync(destination, safeName);
            await LoadConversationListAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Rename conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось переименовать: {ex.Message}";
        }
    }

    private async void DeleteConversation(object? sender, RoutedEventArgs e)
    {
        var path = SelectedConversationPath();
        if (path is null || _activeRun is not null) return;
        try
        {
            await ConversationStore.DeleteAsync(path);
            _conversation.Reset(ConversationStore.NewConversationPath(_conversation.ConversationDirectory));
            Messages.Children.Clear(); _toolCards.Clear();
            await AddMessageAsync(new(MessageRole.Assistant, "Разговор удалён. Новый диалог готов.", DateTimeOffset.Now));
            await LoadConversationListAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error("Delete conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось удалить: {ex.Message}";
        }
    }

    private async void ExportConversation(object? sender, RoutedEventArgs e)
    {
        var path = SelectedConversationPath();
        if (path is null) return;
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = Path.GetFileName(path), FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
        var destination = file?.TryGetLocalPath();
        if (destination is null) return;
        try { await ConversationStore.ExportAsync(path, destination); ConnectionStatus.Text = "Разговор экспортирован"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error("Export conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось экспортировать: {ex.Message}";
        }
    }

    private async void ImportConversation(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        var source = file.SingleOrDefault()?.TryGetLocalPath();
        if (source is null) return;
        try
        {
            _conversation.LoadVersion++;
            _conversation.ConversationFilePath = await ConversationStore.ImportAsync(source, _conversation.ConversationDirectory, _project.Id);
            var document = await ConversationStore.LoadDocumentAsync(_conversation.ConversationFilePath);
            _conversation.CreatedAt = document?.CreatedAt ?? DateTimeOffset.Now;
            _conversation.Title = document?.Title;
            Messages.Children.Clear(); _conversation.History.Clear();
            _toolCards.Clear();
            foreach (var message in document?.Messages ?? []) await AddMessageAsync(message, persist: false);
            await LoadConversationListAsync();
            ConversationList.SelectedItem = ConversationList.Items.OfType<ConversationSummary>().FirstOrDefault(item => PathsEqual(item.Path, _conversation.ConversationFilePath));
            ConnectionStatus.Text = "Разговор импортирован";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Import conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось импортировать: {ex.Message}";
        }
    }

    private string? SelectedConversationPath()
    {
        if (ConversationList.SelectedItem is not ConversationSummary summary) return null;
        var path = Path.GetFullPath(summary.Path);
        var root = Path.GetFullPath(_conversation.ConversationDirectory) + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static bool PathsEqual(string left, string right) => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private async Task<string?> PromptAsync(string title, string initial)
    {
        var input = new TextBox { Text = initial, MinWidth = 300 };
        var result = new TaskCompletionSource<string?>();
        var window = new Window { Title = title, Width = 420, Height = 150, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new StackPanel { Spacing = 12, Margin = new Avalonia.Thickness(18), Children = { input, new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right } } } };
        ((Button)((StackPanel)window.Content).Children[1]).Click += (_, _) => { result.TrySetResult(input.Text); window.Close(); };
        window.Closed += (_, _) => result.TrySetResult(null);
        await window.ShowDialog(this);
        return await result.Task;
    }
    private async void Settings(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settings = await AgentSettings.LoadAsync(SettingsPath);
            var projects = await ProjectStore.LoadAsync(ProjectsPath);
            if (await new SettingsWindow(settings.Validate(), SettingsPath, projects, _tools.Names, _ollama).ShowDialog<bool>(this))
                await AddMessageAsync(new(MessageRole.Assistant, "Настройки сохранены. Перезапустите приложение для их применения.", DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            _logger.Error("Settings dialog failed", ex, "ui");
            await AddMessageAsync(new(MessageRole.Tool, $"Ошибка настроек: {ex.Message}", DateTimeOffset.Now));
        }
    }
    private void RefreshModels(object? sender, RoutedEventArgs e) => _ = LoadModelsAsync();

    private async Task LoadProjectsAsync()
    {
        try
        {
            var projects = await ProjectStore.LoadAsync(ProjectsPath);
            ProjectBox.ItemsSource = projects;
            ProjectBox.SelectedItem = projects.FirstOrDefault(project => project.Id == _project.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.Error("Load projects failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось загрузить проекты: {ex.Message}";
        }
    }

    private async void ProjectSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!_projectSelectionReady || ProjectBox.SelectedItem is not Project project || project.Id == _project.Id) return;
        try
        {
            await SwitchProjectAsync(project);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException or DirectoryNotFoundException)
        {
            _logger.Error("Switch project failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось переключить проект: {ex.Message}";
        }
    }

    private async void CreateProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ProjectWindow();
            if (await dialog.ShowDialog<bool>(this) && dialog.Result is { } project)
            {
                var projects = (await ProjectStore.LoadAsync(ProjectsPath)).ToList();
                projects.Add(project);
                await ProjectStore.SaveAsync(ProjectsPath, projects);
                await SwitchProjectAsync(project, createInitialConversation: true);
                await LoadProjectsAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or DirectoryNotFoundException)
        {
            ConnectionStatus.Text = $"Не удалось создать проект: {ex.Message}";
        }
    }

    private async Task SwitchProjectAsync(Project project, bool createInitialConversation = false)
    {
        await CancelActiveRunAsync();
        _conversation.LoadVersion++;
        _project = project;
        _conversation.ConversationDirectory = project.ConversationDirectory(ApplicationDirectory);
        _conversation.ConversationFilePath = createInitialConversation
            ? ConversationStore.NewConversationPath(_conversation.ConversationDirectory)
            : Path.Combine(_conversation.ConversationDirectory, "conversation.json");
        _conversation.CreatedAt = DateTimeOffset.Now;
        _conversation.Title = null;
        if (!createInitialConversation && !File.Exists(_conversation.ConversationFilePath))
        {
            var existingConversations = await ConversationStore.ListAsync(_conversation.ConversationDirectory);
            _conversation.ConversationFilePath = existingConversations.Count > 0
                ? existingConversations
                    .Select(name => Path.Combine(_conversation.ConversationDirectory, name))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .First()
                : ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
        }
        CurrentProjectName.Text = project.Name;
        CurrentProjectPath.Text = project.RootPath;
        _runtime?.Dispose();
        _runtime = _runtimeFactory.Create(
            _settings,
            project,
            new ToolApprovalPolicy(new UiToolApproval(this)),
            new UiPlanApproval(this));
        _ollama = _runtime.Ollama;
        _tools = _runtime.Tools;
        _agent = _runtime.Agent;
        _agent.PlanningMode = PlanningModeBox.IsChecked == true;
        WireAgentEvents();
        UpdateToolsList();
        _conversation.History.Clear();
        Messages.Children.Clear();
        _toolCards.Clear();
        ConversationDocument? document = null;
        try { document = await ConversationStore.LoadDocumentAsync(_conversation.ConversationFilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Restore conversation failed", ex, "ui");
            ConnectionStatus.Text = $"Не удалось восстановить разговор: {ex.Message}";
            _conversation.ConversationFilePath = ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
            _conversation.CreatedAt = DateTimeOffset.Now;
            _conversation.Title = null;
        }
        if (document is not null)
        {
            _conversation.CreatedAt = document.CreatedAt;
            _conversation.Title = document.Title;
        }
        var messages = document?.Messages ?? [];
        if (messages.Count == 0) await AddMessageAsync(new(MessageRole.Assistant, $"Проект «{project.Name}» готов.", DateTimeOffset.Now));
        else foreach (var message in messages) await AddMessageAsync(message, persist: false);
        await LoadConversationListAsync();
    }

    private void WireAgentEvents()
    {
        var agent = _agent;
        if (agent.Journal is { } journal)
        {
            journal.EntryAdded += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_agent, agent)) UpdateWorkflowList(journal.Entries);
            });
            UpdateWorkflowList(journal.Entries);
        }
    }

    private void UpdateWorkflowList(IReadOnlyList<WorkflowEntry> entries)
    {
        WorkflowList.ItemsSource = entries.TakeLast(12).Reverse().Select(entry =>
        {
            var button = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Avalonia.Thickness(8, 5),
                Content = new TextBlock { Text = $"{entry.Name} · {entry.Status}\n{entry.Summary}", TextWrapping = TextWrapping.Wrap }
            };
            button.Click += async (_, _) => await ShowWorkflowEntryAsync(entry);
            return button;
        }).ToArray();
    }

    private async Task ShowWorkflowEntryAsync(WorkflowEntry entry)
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

    private void UpdateToolCard(ToolExecutionEvent execution)
    {
        if (!_toolCards.TryGetValue(execution.CallId, out var card))
        {
            var status = new TextBlock { Foreground = Brush("#F0C477") };
            var output = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C8D6E5") };
            var retry = new Button { Content = "Повторить", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = false };
            var cancel = new Button { Content = "Отменить", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = false };
            retry.Click += async (_, _) =>
            {
                if (_activeRun is not null) return;
                retry.IsEnabled = false;
                try
                {
                    var answer = await ExecuteAgentRunAsync(cancellationToken =>
                        _agent.RetryToolAndContinueAsync(
                            ModelBox.SelectedItem as string ?? "llama3.2",
                            _conversation.History,
                            new ChatToolCall(execution.CallId, execution.Name, execution.Arguments),
                            cancellationToken));
                    ResetStreamingCard();
                    await AddMessageAsync(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
                }
                catch (OperationCanceledException) { ResetStreamingCard(); }
                catch (Exception ex) { ResetStreamingCard(); output.Text = ex.Message; }
            };
            cancel.Click += (_, _) =>
            {
                cancel.IsEnabled = false;
                _agent.CancelStep(execution.CallId);
            };
            Messages.Children.Add(new Border
            {
                Background = Brush("#101D27"),
                BorderBrush = Brush("#3A594F"),
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(6),
                Padding = new Avalonia.Thickness(10),
                Margin = new Avalonia.Thickness(0, 4),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                {
                    new TextBlock { Text = $"TOOL · {execution.Name}", Foreground = Brush("#83E0BF"), FontWeight = FontWeight.Bold },
                    new TextBlock { Text = execution.Arguments, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), Foreground = Brush("#B8C7D8") },
                    status, output, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { retry, cancel } }
                }
                }
            });
            card = (status, retry, cancel, output);
            _toolCards[execution.CallId] = card;
        }
        var duration = execution.Duration is { } elapsed ? $" · {elapsed.TotalSeconds:F1} с" : "";
        card.Status.Text = execution.Status switch
        {
            ToolExecutionStatus.Started => "Ожидание результата...",
            ToolExecutionStatus.AwaitingApproval => "Ожидание подтверждения пользователя...",
            ToolExecutionStatus.Completed => $"Завершено{duration}",
            ToolExecutionStatus.Failed => $"Ошибка{duration}",
            ToolExecutionStatus.Cancelled => $"Отменено{duration}",
            _ => execution.Status.ToString()
        };
        card.Status.Foreground = Brush(execution.Status == ToolExecutionStatus.Failed ? "#F07B7B" : execution.Status == ToolExecutionStatus.Cancelled ? "#E0A35B" : execution.Status == ToolExecutionStatus.Completed ? "#7BD88F" : "#F0C477");
        card.Output.Text = execution.Status == ToolExecutionStatus.Failed ? execution.Error : execution.Output;
        card.Retry.IsEnabled = execution.Status is ToolExecutionStatus.Completed or ToolExecutionStatus.Failed;
        card.Cancel.IsEnabled = execution.Status is ToolExecutionStatus.Started or ToolExecutionStatus.AwaitingApproval;
    }

    private void UpdateToolsList()
    {
        ToolsList.ItemsSource = _tools.Names.Select(x => new CheckBox
        {
            Content = x.Replace('_', ' '),
            Tag = x,
            IsChecked = _settings.ToolPolicy.EnabledTools.Contains(x, StringComparer.OrdinalIgnoreCase),
            Foreground = Brush("#D4DEEF"),
            Margin = new Avalonia.Thickness(0, 3)
        });
    }

    private static SolidColorBrush Brush(string value) => new(Color.Parse(value));

    private Border CreateMessageCard(ChatMessage message)
    {
        var role = message.Role;
        var card = new Border
        {
            Background = Brush(role switch { MessageRole.User => "#1A2A40", MessageRole.Tool => "#101D27", MessageRole.System => "#1A1530", _ => "#101D27" }),
            BorderBrush = Brush(role switch { MessageRole.User => "#2B4A6B", MessageRole.Tool => "#3A594F", MessageRole.System => "#3A3060", _ => "#3A594F" }),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(6),
            Padding = new Avalonia.Thickness(10),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var panel = new StackPanel { Spacing = 4 };
        var header = new DockPanel();

        var roleLabel = role switch { MessageRole.User => "ВЫ", MessageRole.Tool => "ИНСТРУМЕНТ", MessageRole.System => "СИСТЕМА", _ => "OLLAMA" };
        var roleColor = role switch { MessageRole.User => "#A9C5FF", MessageRole.Tool => "#F0C477", MessageRole.System => "#C7B3F5", _ => "#83E0BF" };
        header.Children.Add(new TextBlock
        {
            Text = roleLabel,
            Foreground = Brush(roleColor),
            FontWeight = FontWeight.Bold
        });

        if (role == MessageRole.User && ReferenceEquals(message, _conversation.History.LastOrDefault(x => x.Role == MessageRole.User)))
        {
            var edit = new Button { Content = "Изменить", FontSize = 11, Padding = new Avalonia.Thickness(8, 3) };
            edit.Click += async (_, _) =>
            {
                ChatHistoryActions.EditLastUserMessage(_conversation.History, message.Content);
                await RefreshMessagesAsync();
                PromptBox.Text = message.Content;
                PromptBox.Focus();
            };
            DockPanel.SetDock(edit, Dock.Right);
            header.Children.Add(edit);
        }

        if (role == MessageRole.Assistant && ReferenceEquals(message, _conversation.History.LastOrDefault(x => x.Role == MessageRole.Assistant)))
        {
            var regenerate = new Button { Content = "Повторить", FontSize = 11, Padding = new Avalonia.Thickness(8, 3) };
            regenerate.Click += async (_, _) => await RegenerateAsync();
            DockPanel.SetDock(regenerate, Dock.Right);
            header.Children.Add(regenerate);
        }

        var copy = new Button { Content = "Копировать", FontSize = 11, Padding = new Avalonia.Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Right, Background = Brush("#24354A"), Foreground = Brush("#D4DEEF") };
        copy.Click += async (_, _) => { var clipboard = TopLevel.GetTopLevel(this)?.Clipboard; if (clipboard is not null) { var transfer = new DataTransfer(); transfer.Add(DataTransferItem.CreateText(message.Content)); await clipboard.SetDataAsync(transfer); } };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        panel.Children.Add(header);

        if (role == MessageRole.Tool && !string.IsNullOrWhiteSpace(message.ToolName))
            panel.Children.Add(new TextBlock { Text = $"РЕЗУЛЬТАТ: {message.ToolName}", Foreground = Brush("#F0C477"), FontSize = 12, FontWeight = FontWeight.Bold });

        panel.Children.Add(new MarkdownMessageControl(message.Content, CopyTextAsync));
        card.Child = panel;
        return card;
    }

    private void UpdateAgentState(AgentRunState state)
    {
        (ConnectionStatus.Text, ConnectionStatus.Foreground) = state switch
        {
            AgentRunState.Connecting => ("● Connecting", Brush("#F5C26B")),
            AgentRunState.Generating => ("● Generating", Brush("#8AB4F8")),
            AgentRunState.ExecutingTool => ("● Executing tool", Brush("#C58AF9")),
            AgentRunState.Completed => ("● Completed", Brush("#7BD88F")),
            AgentRunState.Failed => ("● Failed", Brush("#F07B7B")),
            _ => ("● Ollama", Brush("#A8B3C7"))
        };
        if (state == AgentRunState.Generating) ResetStreamingCard();
        if (state is AgentRunState.Connecting or AgentRunState.Generating or AgentRunState.ExecutingTool)
            RunDurationStatus.Text = $"{state} · {_runStopwatch?.Elapsed.TotalSeconds:F1} с";
    }

    private static string ApplicationDirectory => AppPaths.ApplicationDirectory;
    private static string SettingsPath => AppPaths.SettingsPath;
    private static string ProjectsPath => AppPaths.ProjectsPath;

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
                         new TextBlock { Text = toolName.StartsWith("git", StringComparison.OrdinalIgnoreCase) || toolName.Equals("github", StringComparison.OrdinalIgnoreCase) ? "Проверьте репозиторий и изменяемые данные перед подтверждением." : "Проверьте аргументы перед подтверждением.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#F0C477") },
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

    private async Task LoadModelsAsync()
    {
        try
        {
            var selected = ModelBox.SelectedItem as string ?? _configuredModel;
            var models = await _ollama.GetModelsAsync();
            ModelBox.ItemsSource = models;
            ModelBox.SelectedItem = AgentSettings.SelectAvailableModel(models, selected);
            ConnectionStatus.Text = models.Count > 0 ? $"● подключено · {models.Count} моделей" : "● подключено · модели не найдены";
            ConnectionStatus.Foreground = new SolidColorBrush(Color.Parse(models.Count > 0 ? "#69DBA7" : "#F2C46D"));
        }
        catch (Exception ex)
        {
            _logger.Warning($"Ollama models unavailable: {ex.Message}", "ui");
            ConnectionStatus.Text = "● Ollama недоступен"; ConnectionStatus.Foreground = new SolidColorBrush(Color.Parse("#F07B7B"));
        }
    }
}
