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

    [Fact]
    public void Sanitize_DeletesScriptAndStyleTogetherWithTheirContent()
    {
        var html = "<p>before</p><script>stealCookies()</script><style>body{display:none}</style><p>after</p>";

        var result = HtmlSanitizer.Sanitize(html);

        Assert.DoesNotContain("stealCookies", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("display:none", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("before", result);
        Assert.Contains("after", result);
    }

    [Fact]
    public void Sanitize_DropsScriptUrlAttributesButKeepsSafeOnes()
    {
        var link = HtmlSanitizer.Sanitize("<a href=\"javascript:alert(1)\">click</a>");
        var image = HtmlSanitizer.Sanitize("<img src=\"data:text/html,<script>1</script>\">");
        var safe = HtmlSanitizer.Sanitize("<a href=\"https://example.com\">ok</a><img src=\"data:image/png;base64,AAA\">");

        Assert.DoesNotContain("javascript:", link, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("click", link);
        Assert.DoesNotContain("data:text/html", image, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://example.com", safe);
        Assert.Contains("data:image/png", safe);
    }

    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://example.com", true)]
    [InlineData("mailto:a@b.c", true)]
    [InlineData("/relative/path", true)]
    [InlineData("#anchor", true)]
    [InlineData("", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("JaVaScRiPt:alert(1)", false)]
    [InlineData("data:text/html,<script>alert(1)</script>", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("javascript&#58;alert(1)", true)]
    public void IsSafeUrl_AllowsOnlyHttpHttpsMailtoAndRelative(string url, bool expected)
        => Assert.Equal(expected, HtmlSanitizer.IsSafeUrl(url));

    [Theory]
    [InlineData("https://host/img.png", true)]
    [InlineData("data:image/png;base64,AAA", true)]
    [InlineData("img/local.png", true)]
    [InlineData("data:text/html,hi", false)]
    [InlineData("data:image/svg+xml,<svg onload=alert(1)>", false)]
    [InlineData("file:///C:/secret.png", false)]
    [InlineData("javascript:alert(1)", false)]
    public void IsSafeImageUrl_AllowsHttpHttpsAndDataImages(string url, bool expected)
        => Assert.Equal(expected, HtmlSanitizer.IsSafeImageUrl(url));

    [Fact]
    public void ExtractPlainText_RemovesMarkupAndScriptContent()
    {
        var text = HtmlSanitizer.ExtractPlainText("Result <b>42</b><script>boom()</script>");

        Assert.Equal("Result 42", text);
    }
}
