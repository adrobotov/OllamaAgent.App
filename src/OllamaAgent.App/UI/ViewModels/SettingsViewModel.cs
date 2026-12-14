using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// State of the settings dialog: the fields being edited, the tool toggles and the save/load callbacks.
/// </summary>
/// <remarks>
/// Free of Avalonia types on purpose, so the dialog logic can be tested without a UI host. The view
/// binds to these properties and calls <see cref="SaveAsync"/> / <see cref="RefreshModelsAsync"/>.
/// </remarks>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly Func<string, Task<IReadOnlyList<string>>> _loadModels;
    private readonly Func<IReadOnlyList<McpServerConfig>, Task> _saveMcp;

    public SettingsViewModel(AgentSettings settings, string path, IEnumerable<Project> projects, IEnumerable<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels, IEnumerable<McpServerConfig>? mcpServers = null, Func<IReadOnlyList<McpServerConfig>, Task>? saveMcp = null)
    {
        _loadModels = loadModels;
        _saveMcp = saveMcp ?? (_ => Task.CompletedTask);
        _original = settings;
        SavePath = path;
        Endpoint = settings.OllamaEndpoint;
        Model = settings.Model;
        Timeout = settings.CommandTimeoutSeconds.ToString();
        History = settings.MaxHistoryMessages.ToString();
        CommandPrefixes = string.Join(", ", settings.ToolPolicy.AllowedCommandPrefixes);
        Unrestricted = settings.ToolPolicy.UnrestrictedTools;
        AllowNetwork = settings.ToolPolicy.AllowNetwork;
        foreach (var project in projects) Projects.Add(project);
        SelectedProject = projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId);
        foreach (var name in toolNames) Tools.Add(new ToolOptionViewModel(name, settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)));
        foreach (var server in mcpServers ?? []) McpServers.Add(McpServerOptionViewModel.From(server));
    }

    /// <summary>File the edited settings are written to.</summary>
    public string SavePath { get; }

    /// <summary>Projects offered as the default project.</summary>
    public ObservableCollection<Project> Projects { get; } = [];

    /// <summary>Tools the model may call, with their current enabled state.</summary>
    public ObservableCollection<ToolOptionViewModel> Tools { get; } = [];

    /// <summary>Configured MCP servers, editable in the dialog.</summary>
    public ObservableCollection<McpServerOptionViewModel> McpServers { get; } = [];

    [ObservableProperty] private string _endpoint = "";
    [ObservableProperty] private string _model = "";
    [ObservableProperty] private string _timeout = "";
    [ObservableProperty] private string _history = "";
    [ObservableProperty] private string _commandPrefixes = "";
    [ObservableProperty] private bool _unrestricted;
    [ObservableProperty] private bool _allowNetwork;
    [ObservableProperty] private Project? _selectedProject;
    [ObservableProperty] private string _modelStatus = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isSaving;

    /// <summary>Models fetched from the address currently in <see cref="Endpoint"/>.</summary>
    public ObservableCollection<string> ModelOptions { get; } = [];

    /// <summary>Selection of the editable model combo; null when the user typed a free-form model name.</summary>
    public object? ModelBoxSelection { get; set; }

    /// <summary>The original settings the dialog was opened with; used as the base for the saved record.</summary>
    private AgentSettings _original = new();

    /// <summary>The model string currently effective: the combo selection when it is a string, else the typed text.</summary>
    public string? EffectiveModel => (ModelBoxSelection as string ?? Model).Trim();

    /// <summary>
    /// Saves the edited settings. Public so the view can await the outcome, and also exposed as the
    /// SaveCommand for the button binding.
    /// </summary>
    [RelayCommand]
    public Task<bool> SaveAsync() => SaveInternalAsync(_original);

    /// <summary>Refreshes the model list from the address in <see cref="Endpoint"/>; exposed as the RefreshModelsCommand.</summary>
    [RelayCommand]
    private Task RefreshModelsAsync() => RefreshModelsInternalAsync();

    /// <summary>Appends an empty MCP server row for the user to fill in.</summary>
    [RelayCommand]
    private void AddMcpServer()
        => McpServers.Add(new McpServerOptionViewModel { Name = $"server{McpServers.Count + 1}" });

    /// <summary>Removes one MCP server row; exposed as the RemoveMcpServerCommand of the row button.</summary>
    [RelayCommand]
    private void RemoveMcpServer(McpServerOptionViewModel? server)
    {
        if (server is not null) McpServers.Remove(server);
    }

    /// <summary>
    /// Lists the models of the address currently in <see cref="Endpoint"/>. Queries the address being typed
    /// rather than the application's live client, because that client still points at the previous endpoint —
    /// and when that one is already down, its empty model list would block saving the new address.
    /// </summary>
    private async Task RefreshModelsInternalAsync()
    {
        var host = OllamaAddress.DisplayName(Endpoint ?? "");
        ModelStatus = $"Загружаю модели с {host}…";
        try
        {
            var models = await _loadModels(Endpoint ?? "");
            ModelOptions.Clear();
            foreach (var model in models) ModelOptions.Add(model);
            var current = EffectiveModel;
            var match = models.FirstOrDefault(name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
            if (match is not null) ModelBoxSelection = match;
            else if (string.IsNullOrWhiteSpace(current) && models.Count > 0) ModelBoxSelection = models[0];
            ModelStatus = models.Count == 0
                ? $"Сервер {host} не вернул доступных моделей."
                : $"Моделей на {host}: {models.Count}.";
        }
        catch (Exception ex)
        {
            ModelStatus = $"Не удалось получить список моделей с {host}: {ex.Message}. Модель можно указать вручную.";
        }
    }

    /// <summary>Validates the fields, writes the settings file and reports validation problems through <see cref="Status"/>.</summary>
    private async Task<bool> SaveInternalAsync(AgentSettings original)
    {
        var selectedModel = EffectiveModel;
        if (!OllamaAddress.TryNormalize(Endpoint, out var normalizedEndpoint, out var endpointError))
        {
            Status = endpointError ?? "Не удалось определить адрес Ollama.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(selectedModel)
            || !int.TryParse(Timeout, out var seconds) || seconds is < 1 or > 3600
            || !int.TryParse(History, out var maximum) || maximum is < 2 or > 1000
            || SelectedProject is not { } selectedProject)
        {
            Status = "Укажите модель, тайм-аут от 1 до 3600, историю от 2 до 1000 и проект по умолчанию.";
            return false;
        }

        var servers = new List<McpServerConfig>();
        foreach (var row in McpServers)
        {
            if (row.IsBlank) continue;
            var server = row.ToConfig();
            var error = McpServerConfig.Validate(server);
            if (error is not null)
            {
                Status = $"MCP-сервер «{row.Name}»: {error}";
                return false;
            }

            servers.Add(server);
        }

        IsSaving = true;
        try
        {
            var updated = original with
            {
                OllamaEndpoint = normalizedEndpoint,
                Model = selectedModel,
                CommandTimeoutSeconds = seconds,
                MaxHistoryMessages = maximum,
                DefaultProjectId = selectedProject.Id,
                ToolPolicy = original.ToolPolicy with
                {
                    UnrestrictedTools = Unrestricted,
                    AllowNetwork = AllowNetwork,
                    AllowedCommandPrefixes = (CommandPrefixes ?? "")
                         .Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToArray(),
                    EnabledTools = Tools.Where(tool => tool.IsChecked).Select(tool => tool.Name).ToArray()
                }
            };
            await updated.SaveAsync(SavePath);
            await _saveMcp(servers);
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Не удалось сохранить настройки: {ex.Message}";
            return false;
        }
        finally { IsSaving = false; }
    }
}
