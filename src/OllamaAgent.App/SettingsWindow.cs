using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace OllamaAgent.App;

public sealed class SettingsWindow : Window
{
    public SettingsWindow(AgentSettings settings, string path, IEnumerable<string> toolNames)
    {
        Title = "Settings";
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
        var endpoint = Field("Ollama endpoint", settings.OllamaEndpoint);
        var model = Field("Model", settings.Model);
        var timeout = Field("Command timeout (seconds)", settings.CommandTimeoutSeconds.ToString());
        var directory = Field("Allowed working directory", settings.WorkingDirectory);
        var history = Field("Maximum history messages", settings.MaxHistoryMessages.ToString());
        panel.Children.Add(new TextBlock { Text = "Enabled tools (confirmation policy is preserved)" });
        var tools = toolNames.Select(name => new CheckBox
        {
            Content = name,
            Tag = name,
            IsChecked = settings.ToolPolicy.EnabledTools.Contains(name, StringComparer.OrdinalIgnoreCase)
        }).ToArray();
        foreach (var tool in tools) panel.Children.Add(tool);
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(status);
        var save = new Button { Content = "Save", HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(save);
        Content = new ScrollViewer { Content = panel };
        save.Click += async (_, _) =>
        {
            if (!Uri.TryCreate(endpoint.Text, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
                || string.IsNullOrWhiteSpace(model.Text)
                || !int.TryParse(timeout.Text, out var seconds) || seconds is < 1 or > 3600
                || !int.TryParse(history.Text, out var maximum) || maximum is < 2 or > 1000
                || (!string.IsNullOrWhiteSpace(directory.Text) && !Directory.Exists(directory.Text)))
            {
                status.Text = "Enter an HTTP(S) endpoint, a model, timeout 1-3600, history 2-1000 and an existing directory.";
                return;
            }
            save.IsEnabled = false;
            try
            {
                var updated = settings with
                {
                    OllamaEndpoint = uri.AbsoluteUri.TrimEnd('/') + "/",
                    Model = model.Text.Trim(),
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
            catch (Exception ex) { status.Text = $"Settings could not be saved: {ex.Message}"; }
            finally { save.IsEnabled = true; }
        };
    }
}
