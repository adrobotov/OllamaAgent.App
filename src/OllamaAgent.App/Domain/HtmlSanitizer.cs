using AngleSharp;
using AngleSharp.Html.Parser;
using AngleSharp.Dom;

namespace OllamaAgent.App;

/// <summary>
/// Sanitizes HTML fragments from model responses, allowing only safe tags and attributes.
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

    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href", "src", "alt", "title", "class"
    };

    private static readonly HtmlParser Parser = new();

    /// <summary>
    /// Sanitizes an HTML fragment, removing disallowed tags and attributes. Returns an empty string when
    /// the input is null or whitespace.
    /// </summary>
    public static string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var document = Parser.ParseDocument(html);
        var body = document.Body ?? throw new InvalidOperationException("Parsed document has no body");

        // Remove disallowed elements recursively.
        RemoveDisallowedElements(body);

        // Remove disallowed attributes.
        RemoveDisallowedAttributes(body);

        return body.InnerHtml;
    }

    private static void RemoveDisallowedElements(IElement root)
    {
        foreach (var element in root.QuerySelectorAll("*").ToArray())
        {
            if (!AllowedTags.Contains(element.TagName))
            {
                // Unwrap: replace the element with its children, preserving text content.
                var parent = element.Parent;
                if (parent is not null)
                {
                    foreach (var child in element.ChildNodes.ToArray())
                    {
                        parent.InsertBefore(child, element);
                    }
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
                }
            }
        }
    }
}
