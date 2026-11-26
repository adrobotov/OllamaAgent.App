using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace OllamaAgent.App;

public sealed class SettingsWindow : Window
{
    public SettingsWindow(AgentSettings settings, string path, IEnumerable<string> toolNames, OllamaClient ollama)
    {
        Title = "Настройки";
        Width = 560;
        Height = 720;
        MinWidth = 400;
        MinHeight = 400;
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
        var model = new ComboBox { IsEditable = false, MinHeight = 34 };
        var refreshModels = new Button { Content = "↻", Width = 38, Padding = new Thickness(10, 6) };
        ToolTip.SetTip(refreshModels, "Обновить список моделей");
        var modelPanel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        modelPanel.Children.Add(model);
        Grid.SetColumn(refreshModels, 1);
        modelPanel.Children.Add(refreshModels);
        panel.Children.Add(modelPanel);
        var modelStatus = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(modelStatus);
        refreshModels.Click += async (_, _) => await LoadModelsAsync();
        _ = LoadModelsAsync();

        var timeout = Field("Тайм-аут команд (секунды)", settings.CommandTimeoutSeconds.ToString());
        panel.Children.Add(new TextBlock { Text = "Рабочий каталог инструментов" });
        var directoryPanel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var directory = new TextBox { Text = settings.WorkingDirectory, MinHeight = 34 };
        var chooseDirectory = new Button { Content = "Выбрать...", Padding = new Thickness(12, 6) };
        directoryPanel.Children.Add(directory);
        Grid.SetColumn(chooseDirectory, 1);
        directoryPanel.Children.Add(chooseDirectory);
        panel.Children.Add(directoryPanel);
        chooseDirectory.Click += async (_, _) =>
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Выберите рабочий каталог",
                AllowMultiple = false
            });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } selectedPath)
                directory.Text = selectedPath;
        };

        var history = Field("Максимальное количество сообщений в истории", settings.MaxHistoryMessages.ToString());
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
        panel.Children.Add(save);
        Content = new ScrollViewer { Content = panel };
        save.Click += async (_, _) =>
        {
            if (!Uri.TryCreate(endpoint.Text, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
                || model.SelectedItem is not string selectedModel || string.IsNullOrWhiteSpace(selectedModel)
                || !int.TryParse(timeout.Text, out var seconds) || seconds is < 1 or > 3600
                || !int.TryParse(history.Text, out var maximum) || maximum is < 2 or > 1000
                || (!string.IsNullOrWhiteSpace(directory.Text) && !Directory.Exists(directory.Text)))
            {
                status.Text = "Укажите HTTP(S)-адрес, модель, тайм-аут от 1 до 3600, историю от 2 до 1000 и существующий каталог.";
                return;
            }
            save.IsEnabled = false;
            try
            {
                var updated = settings with
                {
                    OllamaEndpoint = uri.AbsoluteUri.TrimEnd('/') + "/",
                    Model = selectedModel,
                    CommandTimeoutSeconds = seconds,
                    WorkingDirectory = directory.Text?.Trim() ?? "",
                    MaxHistoryMessages = maximum,
                    ToolPolicy = settings.ToolPolicy with
                    {
                        EnabledTools = tools.Where(tool => tool.IsChecked == true).Select(tool => (string)tool.Tag!).ToArray()
                    }
                };
                await updated.SaveAsync(path);
                Close(true);
            }
            catch (Exception ex) { status.Text = $"Не удалось сохранить настройки: {ex.Message}"; }
            finally { save.IsEnabled = true; }
        };

        async Task LoadModelsAsync()
        {
            try
            {
                var models = await ollama.GetModelsAsync();
                model.ItemsSource = models;
                model.SelectedItem = models.Contains(settings.Model, StringComparer.OrdinalIgnoreCase)
                    ? models.First(x => string.Equals(x, settings.Model, StringComparison.OrdinalIgnoreCase))
                    : models.FirstOrDefault();
                modelStatus.Text = models.Count == 0 ? "Сервер не вернул доступных моделей." : "";
            }
            catch (Exception ex)
            {
                modelStatus.Text = $"Не удалось загрузить модели с сервера: {ex.Message}";
            }
        }
    }
}
