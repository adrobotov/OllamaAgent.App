using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class MarkdownOutputSanitizerTests
{
    [Fact]
    public void Sanitize_DropsScriptBlockWithContent()
    {
        var input = "Some text\n<script>stealCookies()</script>\nMore text";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("stealCookies", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Some text", result);
        Assert.Contains("More text", result);
    }

    [Fact]
    public void Sanitize_DropsStyleBlockWithContent()
    {
        var input = "Intro\n<style>body{display:none!important}</style>\nOutro";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("display:none", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_NeutralizesDangerousLinkTargets()
    {
        var input = "Click [here](javascript:alert(1)) or [safe](https://example.com)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("javascript:", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("safe", result);
        Assert.Contains("https://example.com", result);
    }

    [Fact]
    public void Sanitize_PreservesRelativeAndAnchorLinks()
    {
        var input = "[relative](/path/to/page) and [anchor](#section)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.Contains("/path/to/page", result);
        Assert.Contains("#section", result);
    }

    [Fact]
    public void Sanitize_KeepsMailtoLinks()
    {
        var input = "Email [me](mailto:admin@example.com)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.Contains("mailto:admin@example.com", result);
    }

    [Fact]
    public void Sanitize_DropsDangerousImageTargets()
    {
        var input = "Image ![x](file:///C:/Windows/win.ini) and ![ok](https://host/img.png)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("file:///C:/Windows/win.ini", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://host/img.png", result);
    }

    [Fact]
    public void Sanitize_NeutralizesDangerousAutolinks()
    {
        var input = "See <javascript:alert(1)> and <https://safe.example.com>";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("javascript:", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://safe.example.com", result);
    }

    [Fact]
    public void Sanitize_LeavesFencedCodeBlocksUntouched()
    {
        var input = "```\nvar x = \"[click](javascript:alert(1))\";\n```\n\nReal: [safe](https://example.com)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.Contains("javascript:alert(1)", result);
        Assert.Contains("https://example.com", result);
    }

    [Fact]
    public void Sanitize_HandlesUnclosedFences()
    {
        var input = "```\n[click](javascript:alert(1))\nNo close fence\n\n[real](https://safe.com)";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.Contains("javascript:alert(1)", result);
        Assert.Contains("https://safe.com", result);
    }

    [Fact]
    public void Sanitize_UrlDecodesBeforeSchemeCheck()
    {
        var input = "[click](java%73cript:alert(1))";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("java%73cript", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_HandlesNullAndEmpty()
    {
        Assert.Equal(string.Empty, MarkdownOutputSanitizer.Sanitize(null));
        Assert.Equal(string.Empty, MarkdownOutputSanitizer.Sanitize(""));
        Assert.Equal(string.Empty, MarkdownOutputSanitizer.Sanitize("   "));
    }

    [Fact]
    public void Sanitize_DropsSelfClosingDangerousTags()
    {
        var input = "text <script/> more";
        var result = MarkdownOutputSanitizer.Sanitize(input);

        Assert.DoesNotContain("script", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_PreservesLineBreaksAndBlockStructure()
    {
        const string input = "# Heading\n\n- first\n- second\n\n```\ncode\n```\n\n| a | b |\n|---|---|\n| 1 | 2 |";

        var result = MarkdownOutputSanitizer.Sanitize(input);

        // The renderer needs the line structure: splitting and re-joining without the newline turns the whole
        // answer into a single paragraph, so headings, lists, fences and tables lose their meaning.
        Assert.Equal(input, result);
    }

    [Fact]
    public void Sanitize_KeepsCarriageReturnsOfCrLfInput()
    {
        var result = MarkdownOutputSanitizer.Sanitize("first\r\nsecond");

        Assert.Equal("first\r\nsecond", result);
    }
}
