using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace OllamaAgent.App;

public sealed partial class SettingsWindow : Window
{
    private readonly AgentSettings _settings;
    private readonly string _path;
    private readonly Func<string, Task<IReadOnlyList<string>>> _loadModels;
    private readonly CheckBox[] _tools;

    public SettingsWindow(AgentSettings settings, string path, IEnumerable<Project> projects, IEnumerable<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels)
    {
        _settings = settings;
        _path = path;
        _loadModels = loadModels;

        InitializeComponent();

        // Populate dynamic values
        EndpointBox.Text = settings.OllamaEndpoint;
        ModelBox.Text = settings.Model;
        TimeoutBox.Text = settings.CommandTimeoutSeconds.ToString();
        ProjectBox.ItemsSource = projects.ToArray();
        ProjectBox.SelectedItem = projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId);
        HistoryBox.Text = settings.MaxHistoryMessages.ToString();
        UnrestrictedCheck.IsChecked = settings.ToolPolicy.UnrestrictedTools;
        AllowNetworkCheck.IsChecked = settings.ToolPolicy.AllowNetwork;
        CommandPrefixesBox.Text = string.Join(", ", settings.ToolPolicy.AllowedCommandPrefixes);

        // Build tool checkboxes
        _tools = toolNames.Select(name => new CheckBox
        {
            Content = name,
            Tag = name,
            IsChecked = settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)
        }).ToArray();
        foreach (var tool in _tools) ToolsPanel.Children.Add(tool);

        // Wire up events
        RefreshModelsButton.Click += async (_, _) => await RefreshModelsAsync();
        EndpointBox.LostFocus += async (_, _) => await RefreshModelsAsync();
        EndpointBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await RefreshModelsAsync(); };
        SaveButton.Click += async (_, _) => await SaveAsync();

        _ = RefreshModelsAsync();
    }

    private async Task SaveAsync()
    {
        var selectedModel = EffectiveModel();
        if (!OllamaAddress.TryNormalize(EndpointBox.Text, out var normalizedEndpoint, out var endpointError))
        {
            StatusText.Text = endpointError;
            return;
        }

        if (string.IsNullOrWhiteSpace(selectedModel)
            || !int.TryParse(TimeoutBox.Text, out var seconds) || seconds is < 1 or > 3600
            || !int.TryParse(HistoryBox.Text, out var maximum) || maximum is < 2 or > 1000
            || ProjectBox.SelectedItem is not Project selectedProject)
        {
            StatusText.Text = "Укажите модель, тайм-аут от 1 до 3600, историю от 2 до 1000 и проект по умолчанию.";
            return;
        }
        SaveButton.IsEnabled = false;
        try
        {
            var updated = _settings with
            {
                OllamaEndpoint = normalizedEndpoint,
                Model = selectedModel,
                CommandTimeoutSeconds = seconds,
                MaxHistoryMessages = maximum,
                DefaultProjectId = selectedProject.Id,
                ToolPolicy = _settings.ToolPolicy with
                {
                    UnrestrictedTools = UnrestrictedCheck.IsChecked == true,
                    AllowNetwork = AllowNetworkCheck.IsChecked == true,
                    AllowedCommandPrefixes = (CommandPrefixesBox.Text ?? "")
                         .Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToArray(),
                    EnabledTools = _tools.Where(tool => tool.IsChecked == true).Select(tool => (string)tool.Tag!).ToArray()
                }
            };
            await updated.SaveAsync(_path);
            Close(true);
        }
        catch (Exception ex) { StatusText.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
        finally { SaveButton.IsEnabled = true; }
    }

    private string? EffectiveModel() => (ModelBox.SelectedItem as string ?? ModelBox.Text)?.Trim();

    private Task RefreshModelsAsync() => LoadModelsAsync(EndpointBox.Text ?? "");

    /// <summary>
    /// Lists the models of the address currently in the field. Querying the application's live client
    /// instead would show the previous server's models and, when that server is already down, leave an
    /// empty list that made the new address impossible to save.
    /// </summary>
    private async Task LoadModelsAsync(string address)
    {
        var host = OllamaAddress.DisplayName(address);
        ModelStatusText.Text = $"Загружаю модели с {host}…";
        try
        {
            var models = await _loadModels(address);
            ModelBox.ItemsSource = models;
            var current = EffectiveModel();
            var match = models.FirstOrDefault(name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
            if (match is not null) ModelBox.SelectedItem = match;
            else if (string.IsNullOrWhiteSpace(current) && models.Count > 0) ModelBox.SelectedItem = models[0];
            ModelStatusText.Text = models.Count == 0
                ? $"Сервер {host} не вернул доступных моделей."
                : $"Моделей на {host}: {models.Count}.";
        }
        catch (Exception ex)
        {
            ModelStatusText.Text = $"Не удалось получить список моделей с {host}: {ex.Message}. Модель можно указать вручную.";
        }
    }
}
