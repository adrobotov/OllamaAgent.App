using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.Input;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

/// <summary>
/// Renders Markdown and, when a <see cref="CopyCommand"/> is supplied, a copy button per code block.
/// </summary>
/// <remarks>
/// The content is driven by bindable properties so the control can be instantiated from a
/// <c>DataTemplate</c>; the parameterized constructor is kept for direct construction in tests.
/// </remarks>
public sealed class MarkdownMessageControl : UserControl
{
    public static readonly StyledProperty<string> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownMessageControl, string>(nameof(Markdown), string.Empty);

    public static readonly StyledProperty<ICommand?> CopyCommandProperty =
        AvaloniaProperty.Register<MarkdownMessageControl, ICommand?>(nameof(CopyCommand));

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

    public MarkdownMessageControl(string markdown, Func<string, Task>? copy = null) : this()
    {
        Markdown = markdown;
        if (copy is not null) CopyCommand = new AsyncRelayCommand<string>(code => copy(code ?? string.Empty));
    }

    /// <summary>Markdown source to render.</summary>
    public string Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    /// <summary>Command invoked with the text of a code block; a button is shown per block when set.</summary>
    public ICommand? CopyCommand
    {
        get => GetValue(CopyCommandProperty);
        set => SetValue(CopyCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty || change.Property == CopyCommandProperty) Rebuild();
    }

    private void Rebuild()
    {
        _panel.Children.Clear();
        var markdown = Markdown ?? string.Empty;
        _panel.Children.Add(new LiveMarkdown.Avalonia.MarkdownRenderer
        {
            MarkdownBuilder = new ObservableStringBuilder(markdown)
        });

        if (CopyCommand is { } command)
        {
            foreach (var (code, index) in MarkdownRenderer.ExtractCodeBlocks(markdown).Select((code, index) => (code, index + 1)))
            {
                var button = new Button { Content = $"Копировать блок кода {index}", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3) };
                var captured = code;
                button.Click += (_, _) => { if (command.CanExecute(captured)) command.Execute(captured); };
                _panel.Children.Add(button);
            }
        }
    }
}
