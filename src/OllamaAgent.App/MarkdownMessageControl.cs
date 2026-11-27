using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

public sealed class MarkdownMessageControl : UserControl
{
    public MarkdownMessageControl(string markdown, Func<string, Task>? copy = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        Styles.Add(new Style(selector => selector.OfType<CodeBlock>())
        {
            Setters =
            {
                new Setter(CodeBlock.AutoSyntaxHighlightProperty, true),
                new Setter(CodeBlock.IsCodeWrappedProperty, false),
                new Setter(CodeBlock.TextWrappingProperty, TextWrapping.NoWrap),
                new Setter(CodeBlock.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto)
            }
        });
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
