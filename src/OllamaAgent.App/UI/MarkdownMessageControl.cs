using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

/// <summary>
/// Renders Markdown. The content is driven by bindable properties so the control can be instantiated from a
/// <c>DataTemplate</c>; the parameterized constructor is kept for direct construction in tests.
/// </summary>
public sealed class MarkdownMessageControl : UserControl
{
    public static readonly StyledProperty<string> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownMessageControl, string>(nameof(Markdown), string.Empty);

    private readonly StackPanel _panel = new() { Spacing = 6 };

    public MarkdownMessageControl()
    {
        Styles.Add(new Style(selector => selector.OfType<CodeBlock>())
        {
            Setters =
            {
                new Setter(CodeBlock.AutoSyntaxHighlightProperty, true),
                new Setter(CodeBlock.IsCodeWrappedProperty, false)
            }
        });
        Content = _panel;
    }

    public MarkdownMessageControl(string markdown) : this()
    {
        Markdown = markdown;
    }

    /// <summary>Markdown source to render.</summary>
    public string Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty) Rebuild();
    }

    private void Rebuild()
    {
        _panel.Children.Clear();
        // Model output is untrusted: unsafe link targets and raw <script>/<style> markup are removed before the
        // renderer sees them, so a click can never hand the OS a javascript: or file: target.
        var markdown = MarkdownOutputSanitizer.Sanitize(Markdown);
        _panel.Children.Add(new LiveMarkdown.Avalonia.MarkdownRenderer
        {
            MarkdownBuilder = new ObservableStringBuilder(markdown)
        });
    }
}
