using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

public sealed class MarkdownMessageControl : UserControl
{
    public MarkdownMessageControl(string markdown, Func<string, Task>? copy = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new LiveMarkdown.Avalonia.MarkdownRenderer
        {
            MarkdownBuilder = new ObservableStringBuilder(markdown)
        });
        if (copy is not null)
        {
            foreach (var (code, index) in MarkdownRenderer.ExtractCodeBlocks(markdown).Select((code, index) => (code, index + 1)))
            {
                var button = new Button { Content = $"Копировать блок кода {index}", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3) };
                button.Click += async (_, _) => await copy(code);
                panel.Children.Add(button);
            }
        }
        Content = panel;
    }
}
