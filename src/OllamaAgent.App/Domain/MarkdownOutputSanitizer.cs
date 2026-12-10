using System.Text;
using System.Text.RegularExpressions;

namespace OllamaAgent.App;

/// <summary>
/// Neutralizes model-authored markup before it reaches the Markdown renderer: drops raw
/// <c>&lt;script&gt;</c>/<c>&lt;style&gt;</c> blocks and rewrites link or image targets whose scheme is not
/// allowed by <see cref="HtmlSanitizer"/>. Fenced code blocks are left untouched so a snippet the model
/// shows as an example stays readable.
/// </summary>
public static class MarkdownOutputSanitizer
{
    private static readonly Regex DangerousRawHtml = new(
        "<\\s*(script|style|iframe|object|embed)[^>]*>.*?<\\s*/\\s*\\1\\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex SelfClosedRawHtml = new(
        "<\\s*(script|style|iframe|object|embed)\\s*/\\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [text](target "optional title") or ![alt](target "optional title")
    private static readonly Regex InlineLink = new(
        "(!?)\\[(?<text>[^\\]]*)\\]\\((?<target>[^\\s)]+)(?<title>[^)]*)\\)",
        RegexOptions.Compiled);

    // <scheme:...> autolinks
    private static readonly Regex Autolink = new(
        "<(?<target>[a-zA-Z][a-zA-Z0-9+.-]*:[^>\\s]+)>",
        RegexOptions.Compiled);

    private const string BlockedTarget = "about:blank";

    /// <summary>Sanitizes Markdown text for display. Null, empty and whitespace-only input become empty.</summary>
    public static string Sanitize(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;

        var builder = new StringBuilder(markdown.Length);
        // The newline belongs to the line that precedes it: dropping it while re-joining turns the whole answer
        // into one paragraph, and the renderer then loses headings, lists, fences and tables.
        var separator = string.Empty;
        foreach (var (line, isCode) in EnumerateLines(markdown))
        {
            builder.Append(separator);
            builder.Append(isCode ? line : SanitizeLine(line));
            separator = "\n";
        }

        return builder.ToString();
    }

    /// <summary>
    /// Splits the source into lines tagged with whether they sit inside a fenced code block. Both ``` and
    /// ~~~ fences are honoured, and an unclosed fence keeps the rest of the text as code.
    /// </summary>
    private static IEnumerable<(string Line, bool IsCode)> EnumerateLines(string markdown)
    {
        var lines = markdown.Split('\n');
        string? fence = null;
        foreach (var raw in lines)
        {
            var trimmed = raw.TrimEnd('\r');
            var candidate = trimmed.TrimStart();
            if (fence is null)
            {
                if (candidate.StartsWith("```", StringComparison.Ordinal) || candidate.StartsWith("~~~", StringComparison.Ordinal))
                {
                    fence = candidate[..3];
                    yield return (raw, true);
                    continue;
                }

                yield return (raw, false);
                continue;
            }

            yield return (raw, true);
            if (candidate.StartsWith(fence, StringComparison.Ordinal) && candidate.TrimEnd().Length == 3) fence = null;
        }
    }

    private static string SanitizeLine(string line)
    {
        var sanitized = DangerousRawHtml.Replace(line, string.Empty);
        sanitized = SelfClosedRawHtml.Replace(sanitized, string.Empty);
        sanitized = InlineLink.Replace(sanitized, ReplaceInlineLink);
        sanitized = Autolink.Replace(sanitized, ReplaceAutolink);
        return sanitized;
    }

    private static string ReplaceInlineLink(Match match)
    {
        var target = match.Groups["target"].Value;
        if (IsAllowedTarget(target, images: match.Groups[1].Value == "!")) return match.Value;

        // The text stays readable; only the unusable target is removed.
        return match.Groups[1].Value == "!"
            ? $"[изображение с небезопасным адресом отклонено]"
            : $"{match.Groups["text"].Value} (ссылка с небезопасной схемой отклонена)";
    }

    private static string ReplaceAutolink(Match match)
    {
        var target = match.Groups["target"].Value;
        return IsAllowedTarget(target, images: false)
            ? match.Value
            : $"<{BlockedTarget}>";
    }

    private static bool IsAllowedTarget(string target, bool images)
    {
        var trimmed = target.Trim();
        if (trimmed.Length == 0) return true;
        // A markdown target may carry an unquoted title: "path" or 'path'.
        var firstQuote = trimmed.IndexOfAny(['"', '\'']);
        if (firstQuote > 0) trimmed = trimmed[..firstQuote].TrimEnd();
        return images ? HtmlSanitizer.IsSafeImageUrl(Unescape(trimmed)) : HtmlSanitizer.IsSafeUrl(Unescape(trimmed));
    }

    /// <summary>Resolves percent-encoded separators so <c>java%73cript:</c> cannot sneak past the scheme check.</summary>
    private static string Unescape(string target)
    {
        if (!target.Contains('%')) return target;
        try { return Uri.UnescapeDataString(target); }
        catch (UriFormatException) { return target; }
    }
}
