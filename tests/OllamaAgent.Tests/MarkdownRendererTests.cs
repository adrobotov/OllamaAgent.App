using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class MarkdownRendererTests
{
    [Fact]
    public void MarkdownRenderer_ExtractsEachFencedCodeBlockWithoutLanguageMarker()
    {
        var blocks = MarkdownRenderer.ExtractCodeBlocks("before\n```csharp\nvar first = 1;\n```\nafter\n```\nsecond\nline\n```");

        Assert.Equal(["var first = 1;", "second\nline"], blocks);
    }

    [Fact]
    public void MarkdownRenderer_PreservesMarkdownAndLatex()
    {
        var html = MarkdownRenderer.ToHtml("# Title\n\n**bold** and $x^2$\n\n$$\n\\frac{-b \\pm \\sqrt{b^2 - 4ac}}{2a}\n$$\n\n| A | B |\n| - | - |\n| 1 | 2 |");
        Assert.Contains("<h1", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("x^2", html);
        Assert.Contains("<table>", html);
        Assert.Contains("math", html);
        Assert.Contains("x^2", html);
        Assert.Contains("\\frac", html);
    }
}
