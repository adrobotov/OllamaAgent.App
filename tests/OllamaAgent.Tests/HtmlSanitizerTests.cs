using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class HtmlSanitizerTests
{
    [Fact]
    public void Sanitize_ReturnsEmptyForNullOrWhitespace()
    {
        Assert.Equal(string.Empty, HtmlSanitizer.Sanitize(null));
        Assert.Equal(string.Empty, HtmlSanitizer.Sanitize(""));
        Assert.Equal(string.Empty, HtmlSanitizer.Sanitize("   "));
    }

    [Fact]
    public void Sanitize_KeepsAllowedTagsAndStripsDisallowed()
    {
        var html = "<p>Hello <b>world</b></p><script>alert('x')</script>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("<p>", result);
        Assert.Contains("<b>world</b>", result);
        Assert.DoesNotContain("<script>", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_RemovesDisallowedAttributes()
    {
        var html = "<p onclick=\"alert(1)\" class=\"safe\">text</p>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.DoesNotContain("onclick", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("class=", result);
    }

    [Fact]
    public void Sanitize_UnwrapsDisallowedElementsPreservingChildren()
    {
        var html = "<div><span>inner</span></div>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("inner", result);
    }

    [Fact]
    public void Sanitize_AllowsTableTags()
    {
        var html = "<table><thead><tr><th>h</th></tr></thead><tbody><tr><td>c</td></tr></tbody></table>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("<table>", result);
        Assert.Contains("<th>h</th>", result);
        Assert.Contains("<td>c</td>", result);
    }

    [Fact]
    public void Sanitize_AllowsHeadingAndListTags()
    {
        var html = "<h1>Title</h1><ul><li>item</li></ul>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("<h1>Title</h1>", result);
        Assert.Contains("<li>item</li>", result);
    }

    [Fact]
    public void Sanitize_AllowsAnchorWithHref()
    {
        var html = "<a href=\"https://example.com\" target=\"_blank\">link</a>";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("href=", result);
        Assert.DoesNotContain("target=", result);
    }

    [Fact]
    public void Sanitize_AllowsImageWithSrcAndAlt()
    {
        var html = "<img src=\"x.png\" alt=\"alt\" width=\"100\">";
        var result = HtmlSanitizer.Sanitize(html);
        Assert.Contains("src=", result);
        Assert.Contains("alt=", result);
        Assert.DoesNotContain("width=", result);
    }
}
