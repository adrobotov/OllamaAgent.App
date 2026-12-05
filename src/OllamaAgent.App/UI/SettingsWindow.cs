using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace OllamaAgent.App;

public sealed partial class SettingsWindow : Window
{
    private readonly AgentSettings _settings;
    private readonly string _path;
    private readonly Func<string, Task<IReadOnlyList<string>>> _loadModels;
    private readonly TextBox _endpoint;
    private readonly ComboBox _model;
    private readonly TextBox _timeout;
    private readonly ComboBox _projectBox;
    private readonly TextBox _history;
    private readonly CheckBox _unrestricted;
    private readonly CheckBox _allowNetwork;
    private readonly TextBox _commandPrefixes;
    private readonly CheckBox[] _tools;
    private readonly TextBlock _modelStatus;
    private readonly TextBlock _status;
    private readonly Button _saveButton;

    public SettingsWindow(AgentSettings settings, string path, IEnumerable<Project> projects, IEnumerable<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels)
    {
        _settings = settings;
        _path = path;
        _loadModels = loadModels;

        InitializeComponent();

        _endpoint = Field("Адрес Ollama", settings.OllamaEndpoint);
        ContentPanel.Children.Add(new TextBlock { Text = "Модель" });
        // Editable on purpose: when the configured server is unreachable the list stays empty, and a
        // non-editable box would leave no way to keep or set the model, which blocked saving a new address.
        _model = new ComboBox { IsEditable = true, Text = settings.Model, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
        var refreshModels = new Button { Content = "↻", Width = 38, Padding = new Thickness(10, 6), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(refreshModels, "Обновить список моделей с адреса выше");
        var modelPanel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        modelPanel.Children.Add(_model);
        Grid.SetColumn(refreshModels, 1);
        modelPanel.Children.Add(refreshModels);
        ContentPanel.Children.Add(modelPanel);
        _modelStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        ContentPanel.Children.Add(_modelStatus);
        refreshModels.Click += async (_, _) => await RefreshModelsAsync();
        _endpoint.LostFocus += async (_, _) => await RefreshModelsAsync();
        _endpoint.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await RefreshModelsAsync(); };
        _ = RefreshModelsAsync();

        _timeout = Field("Тайм-аут команд (секунды)", settings.CommandTimeoutSeconds.ToString());
        ContentPanel.Children.Add(new TextBlock { Text = "Проект по умолчанию" });
        _projectBox = new ComboBox
        {
            ItemsSource = projects.ToArray(),
            SelectedItem = projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId),
            MinHeight = 34,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ContentPanel.Children.Add(_projectBox);
        _history = Field("Максимальное количество сообщений в истории", settings.MaxHistoryMessages.ToString());
        _unrestricted = new CheckBox
        {
            Content = "Режим разработчика: разрешить unrestricted tools",
            IsChecked = settings.ToolPolicy.UnrestrictedTools,
            Foreground = Brushes.OrangeRed
        };
        ContentPanel.Children.Add(_unrestricted);
        ContentPanel.Children.Add(new TextBlock
        {
            Text = "Внимание: этот режим снимает ограничения каталогов и команд. Включайте его только для доверенных локальных сценариев.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.OrangeRed
        });
        _allowNetwork = new CheckBox
        {
            Content = "Разрешить сетевой доступ (web search)",
            IsChecked = settings.ToolPolicy.AllowNetwork
        };
        ContentPanel.Children.Add(_allowNetwork);
        _commandPrefixes = Field("Разрешённые команды (через запятую)", string.Join(", ", settings.ToolPolicy.AllowedCommandPrefixes));
        ContentPanel.Children.Add(new TextBlock
        {
            Text = "По умолчанию список команд пуст: command и terminal не смогут запускать произвольные исполняемые файлы.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Brushes.Gray
        });
        ContentPanel.Children.Add(new TextBlock { Text = "Доступные инструменты" });
        _tools = toolNames.Select(name => new CheckBox
        {
            Content = name,
            Tag = name,
            IsChecked = settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)
        }).ToArray();
        foreach (var tool in _tools) ContentPanel.Children.Add(tool);
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        ContentPanel.Children.Add(_status);

        _saveButton = SaveButton;
        _saveButton.Click += async (_, _) => await SaveAsync();
    }

    private TextBox Field(string label, string value)
    {
        ContentPanel.Children.Add(new TextBlock { Text = label });
        var input = new TextBox { Text = value };
        ContentPanel.Children.Add(input);
        return input;
    }

    private async Task SaveAsync()
    {
        var selectedModel = EffectiveModel();
        if (!OllamaAddress.TryNormalize(_endpoint.Text, out var normalizedEndpoint, out var endpointError))
        {
            _status.Text = endpointError;
            return;
        }

        if (string.IsNullOrWhiteSpace(selectedModel)
            || !int.TryParse(_timeout.Text, out var seconds) || seconds is < 1 or > 3600
            || !int.TryParse(_history.Text, out var maximum) || maximum is < 2 or > 1000
            || _projectBox.SelectedItem is not Project selectedProject)
        {
            _status.Text = "Укажите модель, тайм-аут от 1 до 3600, историю от 2 до 1000 и проект по умолчанию.";
            return;
        }
        _saveButton.IsEnabled = false;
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
                    UnrestrictedTools = _unrestricted.IsChecked == true,
                    AllowNetwork = _allowNetwork.IsChecked == true,
                    AllowedCommandPrefixes = (_commandPrefixes.Text ?? "")
                         .Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToArray(),
                    EnabledTools = _tools.Where(tool => tool.IsChecked == true).Select(tool => (string)tool.Tag!).ToArray()
                }
            };
            await updated.SaveAsync(_path);
            Close(true);
        }
        catch (Exception ex) { _status.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
        finally { _saveButton.IsEnabled = true; }
    }

    private string? EffectiveModel() => (_model.SelectedItem as string ?? _model.Text)?.Trim();

    private Task RefreshModelsAsync() => LoadModelsAsync(_endpoint.Text ?? "");

    /// <summary>
    /// Lists the models of the address currently in the field. Querying the application's live client
    /// instead would show the previous server's models and, when that server is already down, leave an
    /// empty list that made the new address impossible to save.
    /// </summary>
    private async Task LoadModelsAsync(string address)
    {
        var host = OllamaAddress.DisplayName(address);
        _modelStatus.Text = $"Загружаю модели с {host}…";
        try
        {
            var models = await _loadModels(address);
            _model.ItemsSource = models;
            var current = EffectiveModel();
            var match = models.FirstOrDefault(name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _model.SelectedItem = match;
            else if (string.IsNullOrWhiteSpace(current) && models.Count > 0) _model.SelectedItem = models[0];
            _modelStatus.Text = models.Count == 0
                ? $"Сервер {host} не вернул доступных моделей."
                : $"Моделей на {host}: {models.Count}.";
        }
        catch (Exception ex)
        {
            _modelStatus.Text = $"Не удалось получить список моделей с {host}: {ex.Message}. Модель можно указать вручную.";
        }
    }
}
