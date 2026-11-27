using Avalonia.Controls;
using Avalonia.Styling;
using LiveMarkdown.Avalonia;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class MarkdownControlTests
{
    [Fact]
    public void CodeBlocks_EnableHighlightingAndScrollWithoutWrapping()
    {
        var control = new MarkdownMessageControl("```csharp\nvar text = \"long line\";\n```");
        var style = Assert.Single(control.Styles.OfType<Style>());
        var setters = style.Setters.OfType<Setter>().ToArray();

        Assert.Contains(setters, setter => setter.Property == CodeBlock.AutoSyntaxHighlightProperty && Equals(setter.Value, true));
        Assert.Contains(setters, setter => setter.Property == CodeBlock.IsCodeWrappedProperty && Equals(setter.Value, false));
        Assert.DoesNotContain(setters, setter => setter.Property == CodeBlock.TextWrappingProperty);
        Assert.DoesNotContain(setters, setter => setter.Property == CodeBlock.HorizontalScrollBarVisibilityProperty);
    }
}
