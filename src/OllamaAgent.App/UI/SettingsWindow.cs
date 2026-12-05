using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace OllamaAgent.App;

public sealed class SettingsWindow : Window
{
    public SettingsWindow(AgentSettings settings, string path, IEnumerable<Project> projects, IEnumerable<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels)
    {
        Title = "Настройки";
        Width = 560;
        Height = 720;
        MinWidth = 400;
        MinHeight = 400;
        VerticalAlignment = VerticalAlignment.Stretch;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(24) };
        TextBox Field(string label, string value)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var input = new TextBox { Text = value };
            panel.Children.Add(input);
            return input;
        }
        var endpoint = Field("Адрес Ollama", settings.OllamaEndpoint);
        panel.Children.Add(new TextBlock { Text = "Модель" });
        // Editable on purpose: when the configured server is unreachable the list stays empty, and a
        // non-editable box would leave no way to keep or set the model, which blocked saving a new address.
        var model = new ComboBox { IsEditable = true, Text = settings.Model, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
        var refreshModels = new Button { Content = "↻", Width = 38, Padding = new Thickness(10, 6), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(refreshModels, "Обновить список моделей с адреса выше");
        var modelPanel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        modelPanel.Children.Add(model);
        Grid.SetColumn(refreshModels, 1);
        modelPanel.Children.Add(refreshModels);
        panel.Children.Add(modelPanel);
        var modelStatus = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(modelStatus);
        refreshModels.Click += async (_, _) => await RefreshModelsAsync();
        endpoint.LostFocus += async (_, _) => await RefreshModelsAsync();
        endpoint.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await RefreshModelsAsync(); };
        _ = RefreshModelsAsync();

        var timeout = Field("Тайм-аут команд (секунды)", settings.CommandTimeoutSeconds.ToString());
        panel.Children.Add(new TextBlock { Text = "Проект по умолчанию" });
        var projectBox = new ComboBox
        {
            ItemsSource = projects.ToArray(),
            SelectedItem = projects.FirstOrDefault(project => project.Id == settings.DefaultProjectId),
            MinHeight = 34,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        panel.Children.Add(projectBox);
        var history = Field("Максимальное количество сообщений в истории", settings.MaxHistoryMessages.ToString());
        var unrestricted = new CheckBox
        {
            Content = "Режим разработчика: разрешить unrestricted tools",
            IsChecked = settings.ToolPolicy.UnrestrictedTools,
            Foreground = Avalonia.Media.Brushes.OrangeRed
        };
        panel.Children.Add(unrestricted);
        panel.Children.Add(new TextBlock
        {
            Text = "Внимание: этот режим снимает ограничения каталогов и команд. Включайте его только для доверенных локальных сценариев.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Foreground = Avalonia.Media.Brushes.OrangeRed
        });
        var allowNetwork = new CheckBox
        {
            Content = "Разрешить сетевой доступ (web search)",
            IsChecked = settings.ToolPolicy.AllowNetwork
        };
        panel.Children.Add(allowNetwork);
        var commandPrefixes = Field("Разрешённые команды (через запятую)", string.Join(", ", settings.ToolPolicy.AllowedCommandPrefixes));
        panel.Children.Add(new TextBlock
        {
            Text = "По умолчанию список команд пуст: command и terminal не смогут запускать произвольные исполняемые файлы.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Avalonia.Media.Brushes.Gray
        });
        panel.Children.Add(new TextBlock { Text = "Доступные инструменты" });
        var tools = toolNames.Select(name => new CheckBox
        {
            Content = name,
            Tag = name,
            IsChecked = settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)
        }).ToArray();
        foreach (var tool in tools) panel.Children.Add(tool);
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(status);

        var save = new Button { Content = "Сохранить", HorizontalAlignment = HorizontalAlignment.Right };

        var bottomPanel = new DockPanel { LastChildFill = true, Margin = new Thickness(24, 0, 24, 24) };
        DockPanel.SetDock(save, Dock.Right);
        bottomPanel.Children.Add(save);

        var root = new DockPanel { LastChildFill = true };
        var scroll = new ScrollViewer { Content = panel };
        DockPanel.SetDock(bottomPanel, Dock.Bottom);
        root.Children.Add(scroll);
        root.Children.Add(bottomPanel);

        Content = root;
        save.Click += async (_, _) =>
        {
            var selectedModel = EffectiveModel();
            if (!OllamaAddress.TryNormalize(endpoint.Text, out var normalizedEndpoint, out var endpointError))
            {
                status.Text = endpointError;
                return;
            }

            if (string.IsNullOrWhiteSpace(selectedModel)
                || !int.TryParse(timeout.Text, out var seconds) || seconds is < 1 or > 3600
                || !int.TryParse(history.Text, out var maximum) || maximum is < 2 or > 1000
                || projectBox.SelectedItem is not Project selectedProject)
            {
                status.Text = "Укажите модель, тайм-аут от 1 до 3600, историю от 2 до 1000 и проект по умолчанию.";
                return;
            }
            save.IsEnabled = false;
            try
            {
                var updated = settings with
                {
                    OllamaEndpoint = normalizedEndpoint,
                    Model = selectedModel,
                    CommandTimeoutSeconds = seconds,
                    MaxHistoryMessages = maximum,
                    DefaultProjectId = selectedProject.Id,
                    ToolPolicy = settings.ToolPolicy with
                    {
                        UnrestrictedTools = unrestricted.IsChecked == true,
                        AllowNetwork = allowNetwork.IsChecked == true,
                        AllowedCommandPrefixes = (commandPrefixes.Text ?? "")
                             .Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .ToArray(),
                        EnabledTools = tools.Where(tool => tool.IsChecked == true).Select(tool => (string)tool.Tag!).ToArray()
                    }
                };
                await updated.SaveAsync(path);
                Close(true);
            }
            catch (Exception ex) { status.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
            finally { save.IsEnabled = true; }
        };

        string? EffectiveModel() => (model.SelectedItem as string ?? model.Text)?.Trim();

        Task RefreshModelsAsync() => LoadModelsAsync(endpoint.Text ?? "");

        /// <summary>
        /// Lists the models of the address currently in the field. Querying the application's live client
        /// instead would show the previous server's models and, when that server is already down, leave an
        /// empty list that made the new address impossible to save.
        /// </summary>
        async Task LoadModelsAsync(string address)
        {
            var host = OllamaAddress.DisplayName(address);
            modelStatus.Text = $"Загружаю модели с {host}…";
            try
            {
                var models = await loadModels(address);
                model.ItemsSource = models;
                var current = EffectiveModel();
                var match = models.FirstOrDefault(name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
                if (match is not null) model.SelectedItem = match;
                else if (string.IsNullOrWhiteSpace(current) && models.Count > 0) model.SelectedItem = models[0];
                modelStatus.Text = models.Count == 0
                    ? $"Сервер {host} не вернул доступных моделей."
                    : $"Моделей на {host}: {models.Count}.";
            }
            catch (Exception ex)
            {
                modelStatus.Text = $"Не удалось получить список моделей с {host}: {ex.Message}. Модель можно указать вручную.";
            }
        }
    }
}
