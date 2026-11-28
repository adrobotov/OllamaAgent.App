using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using System.Diagnostics;

namespace OllamaAgent.App;

public partial class MainWindow : Window
{
    private OllamaClient _ollama = null!;
    private AgentTools _tools = null!;
    private AgentOrchestrator _agent = null!;
    private readonly List<ChatMessage> _history = [];
    private readonly Dictionary<string, (TextBlock Status, Button Retry, Button Cancel, TextBlock Output)> _toolCards = [];
    private string _configuredModel = "";
    private Project _project = null!;
    private string _conversationDirectory = "";
    private string _conversationPath = "";
    private CancellationTokenSource? _activeRun;
    private Stopwatch? _runStopwatch;
    private AgentSettings _settings = null!;
    private bool _projectSelectionReady;

    public MainWindow()
    {
        InitializeComponent();
        ProductVersion.Text = $"Версия {ProductInfo.Version}";
        AddHandler(InputElement.KeyDownEvent, PromptKeyDown, RoutingStrategies.Tunnel);
        Opened += InitializeAsync;
    }

    private async void InitializeAsync(object? sender, EventArgs e)
    {
        Opened -= InitializeAsync;
        try
        {
            await InitializeRuntimeAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or DirectoryNotFoundException)
        {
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
        _conversationDirectory = _project.ConversationDirectory(ApplicationDirectory);
        _conversationPath = Path.Combine(_conversationDirectory, "conversation.json");
        var legacyConversationPath = Path.Combine(ApplicationDirectory, "conversation.json");
        if (_project.Name == "Default" && File.Exists(legacyConversationPath)
            && (await ConversationStore.ListAsync(_conversationDirectory)).Count == 0)
        {
            _conversationPath = ConversationStore.NewConversationPath(_conversationDirectory);
            await ConversationStore.MigrateLegacyAsync(legacyConversationPath, _conversationPath);
        }
        CurrentProjectName.Text = _project.Name;
        CurrentProjectPath.Text = _project.RootPath;
        var projectPolicy = settings.CreateToolPolicy() with { AllowedDirectories = [_project.RootPath], WorkingDirectory = _project.RootPath };
        _ollama = new OllamaClient(new HttpClient { BaseAddress = new Uri(settings.OllamaEndpoint), Timeout = Timeout.InfiniteTimeSpan });
        _tools = new AgentTools(commandTimeout: TimeSpan.FromSeconds(settings.CommandTimeoutSeconds), policy: projectPolicy, approval: new ToolApprovalPolicy(new UiToolApproval(this)));
        _agent = new AgentOrchestrator(_ollama, _tools, settings.MaxHistoryMessages, new UiPlanApproval(this))
        {
            PlanningMode = PlanningModeBox.IsChecked == true,
            Journal = new WorkflowJournal(Path.Combine(_conversationDirectory, "workflow.ndjson"))
        };
        WireAgentEvents();
        UpdateToolsList();
        IReadOnlyList<ChatMessage> savedMessages = [];
        try { savedMessages = await ConversationStore.LoadAsync(_conversationPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConnectionStatus.Text = $"Не удалось восстановить разговор: {ex.Message}";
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
        using var runCancellation = new CancellationTokenSource();
        _activeRun = runCancellation;
        _runStopwatch = Stopwatch.StartNew();
        RunDurationStatus.Text = "Выполняется · 0,0 с";
        StopButton.IsEnabled = true;
        try
        {
            var enabledTools = ToolsList.Items.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => x.Tag?.ToString() ?? "").ToArray();
            var answer = await _agent.RunAsync(ModelBox.SelectedItem as string ?? "llama3.2", _history, enabledTools, runCancellation.Token);
            await AddMessageAsync(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
        }
        catch (OperationCanceledException) { await AddMessageAsync(new(MessageRole.Tool, "Генерация остановлена.", DateTimeOffset.Now)); }
        catch (Exception ex) { await AddMessageAsync(new(MessageRole.Tool, $"Ошибка агента: {ex.Message}", DateTimeOffset.Now)); }
        finally
        {
            _runStopwatch?.Stop();
            RunDurationStatus.Text = $"Завершено · {_runStopwatch?.Elapsed.TotalSeconds:F1} с";
            if (ReferenceEquals(_activeRun, runCancellation)) _activeRun = null;
            _runStopwatch = null;
            StopButton.IsEnabled = false;
        }
    }

    private void Stop(object? sender, RoutedEventArgs e) => _activeRun?.Cancel();

    private async Task AddMessageAsync(ChatMessage message, bool persist = true, bool addToHistory = true)
    {
        if (addToHistory) _history.Add(message);
        var card = new Border { Background = Brush(message.Role switch { MessageRole.User => "#20324B", MessageRole.Tool => "#192B30", _ => "#172333" }), BorderBrush = Brush(message.Role switch { MessageRole.User => "#354D6B", MessageRole.Tool => "#2B4A45", _ => "#2C3D52" }), BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(12), Padding = new Avalonia.Thickness(18), HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 1000 };
        var panel = new StackPanel { Spacing = 8 };
        var header = new DockPanel(); header.Children.Add(new TextBlock { Text = message.Role == MessageRole.User ? "ВЫ" : message.Role == MessageRole.Tool ? "ИНСТРУМЕНТ" : "OLLAMA", Foreground = Brush(message.Role switch { MessageRole.User => "#A9C5FF", MessageRole.Tool => "#F0C477", _ => "#83E0BF" }), FontWeight = FontWeight.Bold });
        if (message.Role == MessageRole.User && ReferenceEquals(message, _history.LastOrDefault(x => x.Role == MessageRole.User)))
        {
            var edit = new Button { Content = "Изменить", FontSize = 11, Padding = new Avalonia.Thickness(8, 3) };
            edit.Click += async (_, _) =>
            {
                ChatHistoryActions.EditLastUserMessage(_history, message.Content);
                await RefreshMessagesAsync();
                PromptBox.Text = message.Content;
                PromptBox.Focus();
            };
            DockPanel.SetDock(edit, Dock.Right); header.Children.Add(edit);
        }
        if (message.Role == MessageRole.Assistant && ReferenceEquals(message, _history.LastOrDefault(x => x.Role == MessageRole.Assistant)))
        {
            var regenerate = new Button { Content = "Повторить", FontSize = 11, Padding = new Avalonia.Thickness(8, 3) };
            regenerate.Click += async (_, _) => await RegenerateAsync();
            DockPanel.SetDock(regenerate, Dock.Right); header.Children.Add(regenerate);
        }
        var copy = new Button { Content = "Копировать", FontSize = 11, Padding = new Avalonia.Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Right, Background = Brush("#24354A"), Foreground = Brush("#D4DEEF") }; copy.Click += async (_, _) => { var clipboard = TopLevel.GetTopLevel(this)?.Clipboard; if (clipboard is not null) { var transfer = new DataTransfer(); transfer.Add(DataTransferItem.CreateText(message.Content)); await clipboard.SetDataAsync(transfer); } };
        DockPanel.SetDock(copy, Dock.Right); header.Children.Add(copy); panel.Children.Add(header);
        if (message.Role == MessageRole.Tool && !string.IsNullOrWhiteSpace(message.ToolName))
            panel.Children.Add(new TextBlock { Text = $"РЕЗУЛЬТАТ: {message.ToolName}", Foreground = Brush("#F0C477"), FontSize = 12, FontWeight = FontWeight.Bold });
        panel.Children.Add(new MarkdownMessageControl(message.Content, CopyTextAsync));
        card.Child = panel; Messages.Children.Add(card);
        if (persist)
        {
            try { await ConversationStore.SaveDocumentAsync(_conversationPath, new(_project.Id, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, _history.ToArray())); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ConnectionStatus.Text = $"Не удалось сохранить разговор: {ex.Message}";
            }
        }
        Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd());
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
        ChatHistoryActions.PrepareRegeneration(_history);
        await RefreshMessagesAsync();
        await RunPromptAsync();
    }

    private async Task RefreshMessagesAsync()
    {
        Messages.Children.Clear();
        foreach (var message in _history.ToArray()) await AddMessageAsync(message, persist: false, addToHistory: false);
        await ConversationStore.SaveDocumentAsync(_conversationPath, new(_project.Id, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, _history.ToArray()));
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
        _conversationPath = ConversationStore.NewConversationPath(_conversationDirectory);
        Messages.Children.Clear(); _history.Clear(); await AddMessageAsync(new(MessageRole.Assistant, "Новый диалог готов.", DateTimeOffset.Now));
        await LoadConversationListAsync();
    }

    private async Task LoadConversationListAsync()
    {
        try
        {
            var conversations = await ConversationStore.SearchAsync(_conversationDirectory, ConversationSearchBox.Text);
            ConversationList.ItemsSource = conversations;
            ConversationList.SelectedItem = conversations.FirstOrDefault(item => PathsEqual(item.Path, _conversationPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConversationList.ItemsSource = Array.Empty<ConversationSummary>();
            ConnectionStatus.Text = $"Не удалось загрузить список разговоров: {ex.Message}";
        }
    }

    private void ConversationSearchChanged(object? sender, TextChangedEventArgs e) => _ = LoadConversationListAsync();

    private async void ConversationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_activeRun is not null || ConversationList.SelectedItem is not ConversationSummary summary) return;
        var path = summary.Path;
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(_conversationDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var messages = await ConversationStore.LoadAsync(path);
            _conversationPath = path;
        Messages.Children.Clear(); _history.Clear();
        _toolCards.Clear();
            foreach (var message in messages) await AddMessageAsync(message, persist: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConnectionStatus.Text = $"Не удалось открыть разговор: {ex.Message}";
        }
    }

    private async void RenameConversation(object? sender, RoutedEventArgs e)
    {
        var path = SelectedConversationPath();
        if (path is null) return;
        var name = await PromptAsync("Переименовать диалог", Path.GetFileNameWithoutExtension(path));
        if (string.IsNullOrWhiteSpace(name)) return;
        var safeName = string.Concat(name.Trim().Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or ' ')).Trim();
        if (safeName.Length == 0) return;
        var destination = ConversationStore.RenamedConversationPath(_conversationDirectory, safeName);
        try
        {
            await ConversationStore.RenameAsync(path, destination);
            _conversationPath = destination;
            await LoadConversationListAsync();
        }
        catch (IOException ex) { ConnectionStatus.Text = $"Не удалось переименовать: {ex.Message}"; }
    }

    private async void DeleteConversation(object? sender, RoutedEventArgs e)
    {
        var path = SelectedConversationPath();
        if (path is null || _activeRun is not null) return;
        try
        {
            await ConversationStore.DeleteAsync(path);
            _conversationPath = Path.Combine(_conversationDirectory, "conversation.json");
            Messages.Children.Clear(); _history.Clear();
            _toolCards.Clear();
            await AddMessageAsync(new(MessageRole.Assistant, "Разговор удалён. Новый диалог готов.", DateTimeOffset.Now));
            await LoadConversationListAsync();
        }
        catch (IOException ex) { ConnectionStatus.Text = $"Не удалось удалить: {ex.Message}"; }
    }

    private async void ExportConversation(object? sender, RoutedEventArgs e)
    {
        var path = SelectedConversationPath();
        if (path is null) return;
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = Path.GetFileName(path), FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
        var destination = file?.TryGetLocalPath();
        if (destination is null) return;
        try { await ConversationStore.ExportAsync(path, destination); ConnectionStatus.Text = "Разговор экспортирован"; }
        catch (IOException ex) { ConnectionStatus.Text = $"Не удалось экспортировать: {ex.Message}"; }
    }

    private async void ImportConversation(object? sender, RoutedEventArgs e)
    {
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        var source = file.SingleOrDefault()?.TryGetLocalPath();
        if (source is null) return;
        try
        {
            _conversationPath = await ConversationStore.ImportAsync(source, _conversationDirectory);
            var messages = await ConversationStore.LoadAsync(_conversationPath);
        Messages.Children.Clear(); _history.Clear();
        _toolCards.Clear();
            foreach (var message in messages) await AddMessageAsync(message, persist: false);
            await LoadConversationListAsync();
            ConversationList.SelectedItem = ConversationList.Items.OfType<ConversationSummary>().FirstOrDefault(item => PathsEqual(item.Path, _conversationPath));
            ConnectionStatus.Text = "Разговор импортирован";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConnectionStatus.Text = $"Не удалось импортировать: {ex.Message}";
        }
    }

    private string? SelectedConversationPath()
    {
        if (ConversationList.SelectedItem is not ConversationSummary summary) return null;
        var path = Path.GetFullPath(summary.Path);
        var root = Path.GetFullPath(_conversationDirectory) + Path.DirectorySeparatorChar;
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
        catch (Exception ex) { await AddMessageAsync(new(MessageRole.Tool, $"Ошибка настроек: {ex.Message}", DateTimeOffset.Now)); }
    }
    private void RefreshModels(object? sender, RoutedEventArgs e) => _ = LoadModelsAsync();

    private async Task LoadProjectsAsync()
    {
        var projects = await ProjectStore.LoadAsync(ProjectsPath);
        ProjectBox.ItemsSource = projects;
        ProjectBox.SelectedItem = projects.FirstOrDefault(project => project.Id == _project.Id);
    }

    private async void ProjectSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!_projectSelectionReady || ProjectBox.SelectedItem is not Project project || project.Id == _project.Id) return;
        await SwitchProjectAsync(project);
    }

    private async void CreateProject(object? sender, RoutedEventArgs e)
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

    private async Task SwitchProjectAsync(Project project, bool createInitialConversation = false)
    {
        _activeRun?.Cancel();
        _project = project;
        _conversationDirectory = project.ConversationDirectory(ApplicationDirectory);
        _conversationPath = createInitialConversation
            ? ConversationStore.NewConversationPath(_conversationDirectory)
            : Path.Combine(_conversationDirectory, "conversation.json");
        CurrentProjectName.Text = project.Name;
        CurrentProjectPath.Text = project.RootPath;
        var policy = _settings.CreateToolPolicy() with { AllowedDirectories = [project.RootPath], WorkingDirectory = project.RootPath };
        _tools = new AgentTools(commandTimeout: TimeSpan.FromSeconds(_settings.CommandTimeoutSeconds), policy: policy, approval: new ToolApprovalPolicy(new UiToolApproval(this)));
        _agent = new AgentOrchestrator(_ollama, _tools, _settings.MaxHistoryMessages, new UiPlanApproval(this))
        {
            PlanningMode = PlanningModeBox.IsChecked == true,
            Journal = new WorkflowJournal(Path.Combine(_conversationDirectory, "workflow.ndjson"))
        };
        WireAgentEvents();
        UpdateToolsList();
        _history.Clear();
        Messages.Children.Clear();
        var messages = await ConversationStore.LoadAsync(_conversationPath);
        if (messages.Count == 0) await AddMessageAsync(new(MessageRole.Assistant, $"Проект «{project.Name}» готов.", DateTimeOffset.Now));
        else foreach (var message in messages) await AddMessageAsync(message, persist: false);
        await LoadConversationListAsync();
    }

    private void WireAgentEvents()
    {
        _agent.StateChanged += (_, state) => Dispatcher.UIThread.Post(() => UpdateAgentState(state));
        _agent.MessageAdded += (_, message) => Dispatcher.UIThread.Post(async () => await AddMessageAsync(message, addToHistory: false));
        _agent.ToolExecutionChanged += (_, execution) => Dispatcher.UIThread.Post(() => UpdateToolCard(execution));
        if (_agent.Journal is { } journal)
        {
            journal.EntryAdded += (_, entry) => Dispatcher.UIThread.Post(() => UpdateWorkflowList(journal.Entries));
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
            Title = $"Workflow · {entry.Name}", Width = 620, Height = 420, CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Avalonia.Thickness(18), Child = new StackPanel { Spacing = 10, Children =
            {
                new TextBlock { Text = $"Статус: {entry.Status} · Длительность: {duration}" },
                new ScrollViewer { Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 320 },
                close
            }}}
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
                retry.IsEnabled = false;
                try
                {
                    await _agent.RetryToolAsync(new ChatToolCall(execution.CallId, execution.Name, execution.Arguments));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { output.Text = ex.Message; }
            };
            cancel.Click += (_, _) =>
            {
                cancel.IsEnabled = false;
                _agent.CancelStep(execution.CallId);
            };
            Messages.Children.Add(new Border
            {
                Background = Brush("#101D27"), BorderBrush = Brush("#3A594F"), BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(6), Padding = new Avalonia.Thickness(10), Margin = new Avalonia.Thickness(0, 4),
                Child = new StackPanel { Spacing = 4, Children =
                {
                    new TextBlock { Text = $"TOOL · {execution.Name}", Foreground = Brush("#83E0BF"), FontWeight = FontWeight.Bold },
                    new TextBlock { Text = execution.Arguments, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), Foreground = Brush("#B8C7D8") },
                    status, output, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { retry, cancel } }
                }}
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
            Content = x.Replace('_', ' '), Tag = x, IsChecked = true,
            Foreground = Brush("#D4DEEF"), Margin = new Avalonia.Thickness(0, 3)
        });
    }

    private static SolidColorBrush Brush(string value) => new(Color.Parse(value));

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
        if (state is AgentRunState.Connecting or AgentRunState.Generating or AgentRunState.ExecutingTool)
            RunDurationStatus.Text = $"{state} · {_runStopwatch?.Elapsed.TotalSeconds:F1} с";
    }

    private static string ApplicationDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent");
    private static string SettingsPath => Path.Combine(ApplicationDirectory, "settings.json");
    private static string ProjectsPath => Path.Combine(ApplicationDirectory, "projects.json");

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
            alwaysAllow = new Button { Content = "Всегда разрешать", MinWidth = 130 };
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
                Title = "Подтверждение плана", Width = 560, Height = 360, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new Border { Padding = new Avalonia.Thickness(20), Child = new StackPanel { Spacing = 14, Children =
                {
                    new TextBlock { Text = "Модель подготовила последовательность действий:" },
                    new ScrollViewer { Content = new TextBlock { Text = plan.Summary, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 230 },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { reject, allow } }
                }}}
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
        catch { ConnectionStatus.Text = "● Ollama недоступен"; ConnectionStatus.Foreground = new SolidColorBrush(Color.Parse("#F07B7B")); }
    }
}
