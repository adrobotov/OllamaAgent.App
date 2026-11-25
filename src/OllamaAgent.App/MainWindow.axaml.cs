using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Controls.Documents;
using Avalonia.Threading;

namespace OllamaAgent.App;

public partial class MainWindow : Window
{
    private readonly OllamaClient _ollama;
    private readonly AgentTools _tools;
    private readonly AgentOrchestrator _agent;
    private readonly List<ChatMessage> _history = [];
    private string _conversationPath = ConversationPath;
    private CancellationTokenSource? _activeRun;

    public MainWindow()
    {
        InitializeComponent();
        var settings = AgentSettings.LoadAsync(SettingsPath).GetAwaiter().GetResult().Validate();
        _ollama = new OllamaClient(new HttpClient { BaseAddress = new Uri(settings.OllamaEndpoint), Timeout = Timeout.InfiniteTimeSpan });
        _tools = new AgentTools(commandTimeout: TimeSpan.FromSeconds(settings.CommandTimeoutSeconds), policy: settings.CreateToolPolicy(), approval: new ToolApprovalPolicy(new UiToolApproval(this)));
        _agent = new AgentOrchestrator(_ollama, _tools, settings.MaxHistoryMessages);
        _agent.StateChanged += (_, state) => Dispatcher.UIThread.Post(() => UpdateAgentState(state));
        _agent.MessageAdded += (_, message) => Dispatcher.UIThread.Post(() => AddMessage(message, addToHistory: false));
        ToolsList.ItemsSource = _tools.Names.Select(x => new CheckBox { Content = x.Replace('_', ' '), Tag = x, IsChecked = true, Foreground = Brush("#D4DEEF"), Margin = new Avalonia.Thickness(0, 3) });
        IReadOnlyList<ChatMessage> savedMessages = [];
        try { savedMessages = ConversationStore.LoadAsync(ConversationPath).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConnectionStatus.Text = $"Не удалось восстановить разговор: {ex.Message}";
        }
        if (savedMessages.Count == 0)
            AddMessage(new(MessageRole.Assistant, "Здравствуйте! Я локальный агент Ollama.\n\nЯ умею работать с файлами, процессами, терминалом, Git/GitHub и веб-поиском. Поддерживаются **Markdown**, таблицы и формулы $E=mc^2$.", DateTimeOffset.Now));
        else foreach (var message in savedMessages) AddMessage(message, persist: false);
        LoadConversationList();
        _ = LoadModelsAsync();
    }

    private async void Send(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        var text = PromptBox.Text?.Trim(); if (string.IsNullOrEmpty(text)) return;
        PromptBox.Text = ""; AddMessage(new(MessageRole.User, text, DateTimeOffset.Now));
        using var runCancellation = new CancellationTokenSource();
        _activeRun = runCancellation;
        StopButton.IsEnabled = true;
        try
        {
            var enabledTools = ToolsList.Items.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => x.Tag?.ToString() ?? "").ToArray();
            var answer = await _agent.RunAsync(ModelBox.SelectedItem as string ?? "llama3.2", _history, enabledTools, runCancellation.Token);
            AddMessage(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
        }
        catch (OperationCanceledException) { AddMessage(new(MessageRole.Tool, "Генерация остановлена.", DateTimeOffset.Now)); }
        catch (Exception ex) { AddMessage(new(MessageRole.Tool, $"Ошибка агента: {ex.Message}", DateTimeOffset.Now)); }
        finally
        {
            if (ReferenceEquals(_activeRun, runCancellation)) _activeRun = null;
            StopButton.IsEnabled = false;
        }
    }

    private void Stop(object? sender, RoutedEventArgs e) => _activeRun?.Cancel();

    private void AddMessage(ChatMessage message, bool persist = true, bool addToHistory = true)
    {
        if (addToHistory) _history.Add(message);
        var card = new Border { Background = Brush(message.Role switch { MessageRole.User => "#20324B", MessageRole.Tool => "#192B30", _ => "#172333" }), BorderBrush = Brush(message.Role switch { MessageRole.User => "#354D6B", MessageRole.Tool => "#2B4A45", _ => "#2C3D52" }), BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(12), Padding = new Avalonia.Thickness(18), HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 1000 };
        var panel = new StackPanel { Spacing = 8 };
        var header = new DockPanel(); header.Children.Add(new TextBlock { Text = message.Role == MessageRole.User ? "ВЫ" : message.Role == MessageRole.Tool ? "ИНСТРУМЕНТ" : "OLLAMA", Foreground = Brush(message.Role switch { MessageRole.User => "#A9C5FF", MessageRole.Tool => "#F0C477", _ => "#83E0BF" }), FontWeight = FontWeight.Bold });
        var copy = new Button { Content = "Копировать", FontSize = 11, Padding = new Avalonia.Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Right, Background = Brush("#24354A"), Foreground = Brush("#D4DEEF") }; copy.Click += async (_, _) => { var clipboard = TopLevel.GetTopLevel(this)?.Clipboard; if (clipboard is not null) { var transfer = new DataTransfer(); transfer.Add(DataTransferItem.CreateText(message.Content)); await clipboard.SetDataAsync(transfer); } };
        DockPanel.SetDock(copy, Dock.Right); header.Children.Add(copy); panel.Children.Add(header);
        if (message.ToolCalls is { Count: > 0 })
        {
            panel.Children.Add(new TextBlock { Text = "ВЫЗОВЫ ИНСТРУМЕНТОВ", Foreground = Brush("#F0C477"), FontWeight = FontWeight.Bold, FontSize = 12 });
            foreach (var call in message.ToolCalls)
            {
                panel.Children.Add(new Border
                {
                    Background = Brush("#101D27"), BorderBrush = Brush("#3A594F"), BorderThickness = new Avalonia.Thickness(1),
                    CornerRadius = new Avalonia.CornerRadius(6), Padding = new Avalonia.Thickness(10),
                    Child = new StackPanel { Spacing = 4, Children =
                    {
                        new TextBlock { Text = call.Name, Foreground = Brush("#83E0BF"), FontWeight = FontWeight.Bold },
                        new TextBlock { Text = call.Arguments, Foreground = Brush("#B8C7D8"), TextWrapping = TextWrapping.Wrap, FontFamily = new Avalonia.Media.FontFamily("Consolas") }
                    }}
                });
            }
        }
        else if (message.Role == MessageRole.Tool && !string.IsNullOrWhiteSpace(message.ToolName))
            panel.Children.Add(new TextBlock { Text = $"РЕЗУЛЬТАТ: {message.ToolName}", Foreground = Brush("#F0C477"), FontSize = 12, FontWeight = FontWeight.Bold });
        panel.Children.Add(new MarkdownMessageControl(message.Content));
        card.Child = panel; Messages.Children.Add(card);
        if (persist)
        {
            try { ConversationStore.SaveAsync(_conversationPath, _history).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ConnectionStatus.Text = $"Не удалось сохранить разговор: {ex.Message}";
            }
        }
        Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd());
    }

    private void PromptKeyDown(object? sender, KeyEventArgs e) { if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) Send(sender, e); }
    private void NewChat(object? sender, RoutedEventArgs e)
    {
        if (_activeRun is not null) return;
        _conversationPath = Path.Combine(ConversationDirectory, $"conversation-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        Messages.Children.Clear(); _history.Clear(); AddMessage(new(MessageRole.Assistant, "Новый диалог готов.", DateTimeOffset.Now));
        LoadConversationList();
    }

    private void LoadConversationList()
    {
        try
        {
            var files = ConversationStore.ListAsync(ConversationDirectory).GetAwaiter().GetResult();
            ConversationList.ItemsSource = files;
            ConversationList.SelectedItem = Path.GetFileName(_conversationPath);
        }
        catch (IOException) { ConversationList.ItemsSource = Array.Empty<string>(); }
    }

    private async void ConversationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_activeRun is not null || ConversationList.SelectedItem is not string fileName) return;
        var path = Path.Combine(ConversationDirectory, fileName);
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(ConversationDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var messages = await ConversationStore.LoadAsync(path);
            _conversationPath = path;
            Messages.Children.Clear(); _history.Clear();
            foreach (var message in messages) AddMessage(message, persist: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ConnectionStatus.Text = $"Не удалось открыть разговор: {ex.Message}";
        }
    }
    private async void Settings(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settings = await AgentSettings.LoadAsync(SettingsPath);
            if (await new SettingsWindow(settings.Validate(), SettingsPath, _tools.Names).ShowDialog<bool>(this))
                AddMessage(new(MessageRole.Assistant, "Настройки сохранены. Перезапустите приложение для их применения.", DateTimeOffset.Now));
        }
        catch (Exception ex) { AddMessage(new(MessageRole.Tool, $"Ошибка настроек: {ex.Message}", DateTimeOffset.Now)); }
    }
    private void RefreshModels(object? sender, RoutedEventArgs e) => _ = LoadModelsAsync();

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
    }

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent", "settings.json");
    private static string ConversationPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent", "conversation.json");
    private static string ConversationDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent");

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
                        new TextBlock { Text = argument, TextWrapping = TextWrapping.Wrap, MaxHeight = 90 },
                        buttons
                    }
                }
            };
        }
    }

    private async Task LoadModelsAsync()
    {
        try
        {
            var selected = ModelBox.SelectedItem as string;
            var models = await _ollama.GetModelsAsync();
            ModelBox.ItemsSource = models;
            if (models.Count > 0) ModelBox.SelectedItem = models.Contains(selected) ? selected : models[0];
            ConnectionStatus.Text = models.Count > 0 ? $"● подключено · {models.Count} моделей" : "● подключено · модели не найдены";
            ConnectionStatus.Foreground = new SolidColorBrush(Color.Parse(models.Count > 0 ? "#69DBA7" : "#F2C46D"));
        }
        catch { ConnectionStatus.Text = "● Ollama недоступен"; ConnectionStatus.Foreground = new SolidColorBrush(Color.Parse("#F07B7B")); }
    }
}
