using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

using OllamaAgent.App.UI;

/// <summary>
/// Drives the main window: owns the open conversation, the project and tool lists, the workflow journal and
/// the agent run. The view binds to this type and supplies window-hosted operations through
/// <see cref="IUiInteraction"/>.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IAppLogger _logger;
    private readonly IAgentRuntimeFactory _runtimeFactory;
    private readonly IUiInteraction _ui;
    private readonly IHttpClientProvider _httpClientProvider;
    private readonly IUpdateChecker _updateChecker;
    private readonly McpToolBridge? _mcpBridge;
    private readonly SkillCatalogProvider? _skills;


    private AgentRuntime? _runtime;
    private IOllamaClient _ollama = null!;
    private AgentTools _tools = null!;
    private AgentOrchestrator _agent = null!;
    private Project _project = null!;
    private AgentSettings _settings = null!;
    private string _configuredModel = "";
    private CancellationTokenSource? _activeRun;
    private TaskCompletionSource? _runCompletion;
    private int _runVersion;
    private bool _projectSelectionReady;
    private readonly ConversationViewModel _conversation = new();
    private readonly Dictionary<string, ToolCardViewModel> _toolCards = [];
    private Stopwatch? _runStopwatch;
    private AgentMetrics? _lastMetrics;
    private StreamingMessageViewModel? _streaming;

    public MainViewModel(IAppLogger logger, IAgentRuntimeFactory runtimeFactory, IUiInteraction ui, IHttpClientProvider? httpClientProvider = null, IUpdateChecker? updateChecker = null, McpToolBridge? mcpBridge = null, SkillCatalogProvider? skills = null)
    {
        _logger = logger;
        _runtimeFactory = runtimeFactory;
        _ui = ui;
        _httpClientProvider = httpClientProvider ?? new HttpClientProvider();
        _updateChecker = updateChecker ?? new UpdateChecker(_httpClientProvider, logger: logger);
        _mcpBridge = mcpBridge;
        _skills = skills;
        Attachments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAttachments));
            SendCommand.NotifyCanExecuteChanged();
        };
        if (mcpBridge is not null)
            mcpBridge.Changed += (_, _) => _ui.Post(ApplyMcpPlugins);
        ProductVersion = UiText.Format("Strings.ProductVersion", "Версия {0}", ProductInfo.Version);
        ConnectionStatus = UiText.Get("Strings.ConnectionChecking", "● проверка...");
        RunDurationStatus = UiText.Get("Strings.StatusReady", "Готово");
    }

    /// <summary>Re-registers the MCP plugins the host currently exposes and refreshes the tool panel.</summary>
    private void ApplyMcpPlugins()
    {
        if (_runtime is null || _mcpBridge is null) return;
        _runtime.Tools.AddPlugins(_mcpBridge.Plugins);
        UpdateToolsList();
    }

    /// <summary>Raised whenever the view should scroll the conversation to the bottom.</summary>
    public event EventHandler? ScrollToEndRequested;

    /// <summary>Mixed list of <see cref="MessageViewModel"/>, <see cref="ToolCardViewModel"/> and the streaming card.</summary>
    public ObservableCollection<object> ConversationItems { get; } = [];

    /// <summary>Pending attachments shown as removable chips above the prompt input.</summary>
    public ObservableCollection<AttachmentChipViewModel> Attachments { get; } = [];

    public bool HasAttachments => Attachments.Count > 0;

    public ObservableCollection<WorkflowItemViewModel> Workflow { get; } = [];

    public ObservableCollection<ConversationSummary> Conversations { get; } = [];

    public ObservableCollection<Project> Projects { get; } = [];

    public ObservableCollection<string> Models { get; } = [];

    public ObservableCollection<ToolOptionViewModel> Tools { get; } = [];

    [ObservableProperty] private string _productVersion = "";
    [ObservableProperty] private string _currentProjectName = "Default";
    [ObservableProperty] private string _currentProjectPath = "";
    [ObservableProperty] private string _connectionStatus = "";
    [ObservableProperty] private string _connectionState = "pending";
    [ObservableProperty] private string _ollamaEndpoint = OllamaAddress.Default;
    [ObservableProperty] private string _runDurationStatus = "";
    [ObservableProperty] private string _prompt = "";
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string? _selectedModel;
    [ObservableProperty] private Project? _selectedProject;
    [ObservableProperty] private ConversationSummary? _selectedConversation;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _isRunning;

    [ObservableProperty] private bool _planningMode;

    internal ConversationViewModel Conversation => _conversation;

    internal AgentOrchestrator Agent => _agent;

    internal Project Project => _project;

    private static string ApplicationDirectory => AppPaths.ApplicationDirectory;

    private static string SettingsPath => AppPaths.SettingsPath;

    private static string ProjectsPath => AppPaths.ProjectsPath;

    private static string SessionPath => AppPaths.SessionPath;

    /// <summary>Loads settings and projects, restores the conversation and starts the runtime.</summary>
    public async Task InitializeAsync()
    {
        var settings = (await AgentSettings.LoadAsync(SettingsPath)).Validate(out var endpointWarning);
        _settings = settings;
        _configuredModel = settings.Model;
        var projectRoot = string.IsNullOrWhiteSpace(settings.WorkingDirectory) ? Environment.CurrentDirectory : settings.WorkingDirectory;
        var session = await SessionStore.LoadAsync(SessionPath);
        _project = await ProjectStore.GetOrCreateDefaultAsync(ProjectsPath, projectRoot);
        var projects = await ProjectStore.LoadAsync(ProjectsPath);
        _project = projects.FirstOrDefault(project => project.Id == session.ProjectId)
            ?? projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId)
            ?? _project;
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
        var restoredConversation = ResolveSessionConversationPath(session.ConversationFile);
        if (restoredConversation is not null)
        {
            _conversation.ConversationFilePath = restoredConversation;
        }
        else if (!File.Exists(_conversation.ConversationFilePath))
        {
            var existingConversations = await ConversationStore.ListAsync(_conversation.ConversationDirectory);
            _conversation.ConversationFilePath = existingConversations.Count > 0
                ? existingConversations
                    .Select(name => Path.Combine(_conversation.ConversationDirectory, name))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .First()
                : ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
        }
        ScrollOffset = session.ScrollOffset;
        CurrentProjectName = _project.Name;
        CurrentProjectPath = _project.RootPath;
        LoadSkills();
        _ = ConnectMcpServersAsync();
        CreateRuntime(_project);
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
            ConnectionStatus = UiText.Format("Strings.ConversationRestoreFailed", "Не удалось восстановить разговор: {0}", ex.Message);
            _conversation.ConversationFilePath = ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
            _conversation.CreatedAt = DateTimeOffset.Now;
            _conversation.Title = null;
        }

        if (savedMessages.Count == 0)
            await AddMessageAsync(new(MessageRole.Assistant, UiText.Get("Strings.WelcomeMessage", "Здравствуйте! Я локальный агент Ollama. Подключён к вашим инструментам: файлы, команды, поиск, репозиторий, календарь. Спросите что-нибудь или выберите навык."), DateTimeOffset.Now));
        else foreach (var message in savedMessages) await AddMessageAsync(message, persist: false);

        // A stored endpoint that cannot be used silently falls back to the default address; without this
        // note the only clue would be the address panel, which reads exactly like a fresh installation.
        if (endpointWarning is not null)
            await AddMessageAsync(new(MessageRole.Tool, UiText.Format("Strings.EndpointRejected", "Сохранённый адрес Ollama не принят ({0}). Используется адрес по умолчанию: {1}.", endpointWarning, OllamaEndpoint), DateTimeOffset.Now), persist: false);

        await LoadConversationListAsync();
        _ = LoadModelsAsync();
        LogIfFaulted(CheckForUpdateAsync(), "Checking for updates");
    }

    /// <summary>Cancels any active run and releases the runtime; called when the window closes.</summary>
    public async Task ShutdownAsync()
    {
        await CancelActiveRunAsync();
        await SaveSessionAsync();
        _runtime?.Dispose();
        _runtime = null;
    }

    private async Task SaveSessionAsync()
    {
        try
        {
            await SessionStore.SaveAsync(SessionPath, new SessionState(_project.Id, Path.GetFileName(_conversation.ConversationFilePath), ScrollOffset));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warning($"Saving session failed: {ex.Message}", "ui");
        }
    }

    private string? ResolveSessionConversationPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var candidate = Path.Combine(_conversation.ConversationDirectory, Path.GetFileName(fileName));
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>Last known conversation scroll offset; restored by the view after loading.</summary>
    public double ScrollOffset { get; private set; }

    /// <summary>Records the current scroll offset so it is persisted with the session.</summary>
    public void SetScrollOffset(double value) => ScrollOffset = Math.Max(0, value);

    private void CreateRuntime(Project project)
    {
        _runtime?.Dispose();
        _runtime = _runtimeFactory.Create(_settings, project, new ToolApprovalPolicy(_ui.ApprovalPrompt), _ui.PlanApproval);
        _ollama = _runtime.Ollama;
        _tools = _runtime.Tools;
        _agent = _runtime.Agent;
        _agent.PlanningMode = PlanningMode;
        // The panel must show the address the live client really talks to, otherwise a saved non-default
        // endpoint is invisible and looks like it was ignored.
        OllamaEndpoint = OllamaAddress.DisplayName(_settings.OllamaEndpoint);
        WireAgentEvents();
        UpdateToolsList();
    }

    internal async Task AddMessageAsync(ChatMessage message, bool persist = true, bool addToHistory = true)
    {
        if (addToHistory) _conversation.History.Add(message);

        if (message.Role == MessageRole.Assistant && message.ToolCalls is { Count: > 0 } toolCalls)
        {
            foreach (var call in toolCalls)
                UpdateToolCard(new ToolExecutionEvent(call.Id, call.Name, ToolArgumentParser.GetDisplayArgument(call.Arguments), ToolExecutionStatus.Started, message.CreatedAt));

            if (string.IsNullOrWhiteSpace(message.Content))
            {
                if (persist) await SaveConversationAsync();
                RequestScroll();
                return;
            }
        }

        if (message.Role == MessageRole.Tool && message.ToolCallId is { } toolCallId && _toolCards.ContainsKey(toolCallId))
        {
            UpdateToolCard(new ToolExecutionEvent(toolCallId, message.ToolName ?? "tool", "", ToolExecutionStatus.Completed, message.CreatedAt, message.CreatedAt, message.Content));
            if (persist) await SaveConversationAsync();
            RequestScroll();
            return;
        }

        ConversationItems.Add(CreateMessage(message));
        if (persist) await SaveConversationAsync();
        RequestScroll();
    }

    private MessageViewModel CreateMessage(ChatMessage message) => new(message, CopyTextCommand, EditMessageCommand, RegenerateCommand)
    {
        CanEdit = message.Role == MessageRole.User && ReferenceEquals(message, _conversation.History.LastOrDefault(x => x.Role == MessageRole.User)),
        CanRegenerate = message.Role == MessageRole.Assistant && ReferenceEquals(message, _conversation.History.LastOrDefault(x => x.Role == MessageRole.Assistant))
    };

    private void UpdateToolCard(ToolExecutionEvent execution)
    {
        if (_toolCards.TryGetValue(execution.CallId, out var card))
        {
            card.Apply(execution);
            return;
        }

        card = new ToolCardViewModel(execution, RetryToolCommand, CancelToolCommand);
        _toolCards[execution.CallId] = card;
        ConversationItems.Add(card);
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
            ConnectionStatus = UiText.Format("Strings.ConversationSaveFailed", "Не удалось сохранить разговор: {0}", ex.Message);
        }
    }

    private void UpdateToolsList()
    {
        Tools.Clear();
        foreach (var name in _tools.Names)
            Tools.Add(new ToolOptionViewModel(name, _settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)));
    }

    private void RequestScroll() => ScrollToEndRequested?.Invoke(this, EventArgs.Empty);

    private async Task RefreshMessagesAsync()
    {
        ConversationItems.Clear();
        _toolCards.Clear();
        foreach (var message in _conversation.History.ToArray()) await AddMessageAsync(message, persist: false, addToHistory: false);
        await SaveConversationAsync();
    }

    [RelayCommand]
    private Task CopyTextAsync(string? text) => _ui.CopyToClipboardAsync(text ?? "");

    private bool CanSend => !IsRunning && (!string.IsNullOrWhiteSpace(Prompt) || HasAttachments);

    partial void OnPromptChanged(string value) => SendCommand.NotifyCanExecuteChanged();

    partial void OnPlanningModeChanged(bool value)
    {
        if (_agent is not null) _agent.PlanningMode = value;
    }
}
