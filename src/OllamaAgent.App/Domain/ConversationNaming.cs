using System.Text;

namespace OllamaAgent.App;

/// <summary>
/// Turns a user supplied conversation name into a value that is safe to use both as a file name and as
/// the visible title.
/// </summary>
/// <remarks>
/// Only letters, digits, spaces, hyphens and underscores survive, so the result can never introduce a path
/// separator, a Windows-reserved character or a traversal segment. Runs of whitespace collapse to a single
/// space, leading and trailing whitespace is dropped, and the result is capped at
/// <see cref="Constants.MaxConversationNameLength"/> characters. An input with nothing usable returns an
/// empty string and the caller keeps the previous name.
/// </remarks>
public static class ConversationNaming
{
    /// <summary>Sanitizes <paramref name="name"/>; returns <see cref="string.Empty"/> when nothing usable remains.</summary>
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";

        var builder = new StringBuilder(name.Length);
        var pendingSpace = false;
        foreach (var character in name.Trim())
        {
            if (char.IsLetterOrDigit(character) || character is '-' or '_')
            {
                if (pendingSpace && builder.Length > 0) builder.Append(' ');
                pendingSpace = false;
                builder.Append(character);
            }
            else if (char.IsWhiteSpace(character))
            {
                pendingSpace = true;
            }
        }

        var result = builder.ToString();
        return result.Length <= Constants.MaxConversationNameLength
            ? result
            : result[..Constants.MaxConversationNameLength].TrimEnd();
    }
}
