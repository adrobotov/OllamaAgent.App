using Avalonia.Controls;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

public sealed class MarkdownMessageControl : UserControl
{
    public MarkdownMessageControl(string markdown)
    {
        Content = new LiveMarkdown.Avalonia.MarkdownRenderer
        {
            MarkdownBuilder = new ObservableStringBuilder(markdown)
        };
    }
}
