using AngleSharp;
using AngleSharp.Html.Parser;
using AngleSharp.Dom;

namespace OllamaAgent.App;

/// <summary>
/// Sanitizes HTML from model responses: removes disallowed tags and attributes, strips dangerous
/// URL schemes and deletes <c>&lt;script&gt;</c> / <c>&lt;style&gt;</c> elements entirely (not just
/// unwrapping them) so no executable content survives.
/// </summary>
public static class HtmlSanitizer
{
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "b", "i", "em", "strong", "code", "pre", "blockquote", "br", "hr",
        "ul", "ol", "li", "dl", "dt", "dd",
        "table", "thead", "tbody", "tr", "th", "td", "caption", "colgroup", "col",
        "h1", "h2", "h3", "h4", "h5", "h6",
        "a", "img", "span", "div", "sup", "sub"
    };

    /// <summary>Elements removed together with their entire subtree (not just unwrapped).</summary>
    private static readonly HashSet<string> RemoveEntirelyTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "object", "embed", "form", "input", "button", "textarea", "select"
    };

    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href", "src", "alt", "title", "class"
    };

    private static readonly string[] AllowedSchemes = ["http", "https", "mailto"];
    private static readonly string[] AllowedImageSchemes = ["http", "https", "data"];

    private static readonly HtmlParser Parser = new();

    /// <summary>
    /// Returns true when the URI has a safe scheme (http, https, mailto) or is a relative reference.
    /// </summary>
    public static bool IsSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true; // relative
        if (!Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var uri)) return false;
        if (!uri.IsAbsoluteUri) return true; // relative reference
        return AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true when the URI is safe for an <c>img src</c> attribute (http, https, data:image/*).
    /// </summary>
    public static bool IsSafeImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (!Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var uri)) return false;
        if (!uri.IsAbsoluteUri) return true;
        if (uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
            // SVG can carry script content; the bitmap loader cannot render it anyway.
            return url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase);
        return AllowedImageSchemes.Length > 0
            && (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Sanitizes an HTML fragment, removing disallowed tags and attributes. Returns an empty string when
    /// the input is null or whitespace.
    /// </summary>
    public static string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var document = Parser.ParseDocument(html);
        var body = document.Body ?? throw new InvalidOperationException("Parsed document has no body");

        // Remove executable/dangerous elements entirely (with their subtree).
        RemoveElementsEntirely(body);

        // Unwrap remaining disallowed elements, preserving text content.
        RemoveDisallowedElements(body);

        // Strip disallowed attributes and dangerous URLs.
        RemoveDisallowedAttributes(body);

        return body.InnerHtml;
    }

    /// <summary>
    /// Reduces an untrusted HTML fragment to plain text: script-ish subtrees are dropped whole and the rest
    /// keeps only its text. Used for external content (web search) that is shown as text, not rendered.
    /// </summary>
    public static string ExtractPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var document = Parser.ParseDocument(html);
        var body = document.Body;
        if (body is null) return string.Empty;

        RemoveElementsEntirely(body);
        return body.TextContent.Trim();
    }

    private static void RemoveElementsEntirely(IElement root)
    {
        foreach (var element in root.QuerySelectorAll(string.Join(",", RemoveEntirelyTags)).ToArray())
            element.Remove();
    }

    private static void RemoveDisallowedElements(IElement root)
    {
        foreach (var element in root.QuerySelectorAll("*").ToArray())
        {
            if (!AllowedTags.Contains(element.TagName))
            {
                var parent = element.Parent;
                if (parent is not null)
                {
                    foreach (var child in element.ChildNodes.ToArray())
                        parent.InsertBefore(child, element);
                    parent.RemoveChild(element);
                }
            }
        }
    }

    private static void RemoveDisallowedAttributes(IElement root)
    {
        foreach (var element in root.QuerySelectorAll("*").ToArray())
        {
            foreach (var attr in element.Attributes.ToArray())
            {
                if (!AllowedAttributes.Contains(attr.Name))
                {
                    element.RemoveAttribute(attr.Name);
                    continue;
                }

                // Validate URL-bearing attributes against allowed schemes.
                if (attr.Name.Equals("href", StringComparison.OrdinalIgnoreCase) && !IsSafeUrl(attr.Value))
                    element.RemoveAttribute(attr.Name);
                else if (attr.Name.Equals("src", StringComparison.OrdinalIgnoreCase) && !IsSafeImageUrl(attr.Value))
                    element.RemoveAttribute(attr.Name);
            }
        }
    }
}
