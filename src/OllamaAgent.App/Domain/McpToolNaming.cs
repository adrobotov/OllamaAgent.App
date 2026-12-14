using System.Text;

namespace OllamaAgent.App;

/// <summary>
/// Flattens an MCP server name and one of its tool names into the single identifier the model sees.
/// </summary>
/// <remarks>
/// Ollama keeps tool names to a small character set and a bounded length, while an MCP server may call its
/// tools anything. The <c>server__tool</c> shape keeps the owner visible in the approval dialog and in the
/// transcript, and the separator is what marks a tool as external to the built-in registry: nothing built in
/// uses a double underscore, so the check is a single index lookup.
/// <para>
/// <see cref="AgentTools"/> matches tool names case-insensitively, so the case is preserved for readability
/// and lowered only where a cache key needs a canonical form. Sanitizing is lossy: two tool names that differ
/// only by a disallowed character collapse to one name, and the registry keeps the first one.
/// </para>
/// </remarks>
public static class McpToolNaming
{
    /// <summary>Separator between the server part and the tool part.</summary>
    public const string Separator = Constants.ExternalToolSeparator;

    /// <summary>The prefix every tool of <paramref name="serverName"/> is registered under.</summary>
    public static string ServerPrefix(string serverName)
        => Sanitize(serverName, Constants.MaxMcpServerNameLength, "server") + Separator;

    /// <summary>Builds the tool name for <paramref name="toolName"/> of <paramref name="serverName"/>.</summary>
    public static string Build(string serverName, string toolName)
    {
        var prefix = ServerPrefix(serverName);
        var budget = Math.Max(1, Constants.MaxToolNameLength - prefix.Length);
        return prefix + Sanitize(toolName, budget, "tool");
    }

    /// <summary>
    /// True for a name carrying the external separator with a non-empty part on both sides. Built-in tools
    /// never contain it, so they are reported as local.
    /// </summary>
    public static bool IsExternalTool(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return false;
        var index = toolName.IndexOf(Separator, StringComparison.Ordinal);
        return index > 0 && index + Separator.Length < toolName.Length;
    }

    /// <summary>
    /// Canonical identity of the server that owns <paramref name="toolName"/>, for approval caching at the
    /// server level. Empty when the tool is local.
    /// </summary>
    public static string ServerKey(string toolName)
    {
        if (!IsExternalTool(toolName)) return "";
        var index = toolName.IndexOf(Separator, StringComparison.Ordinal);
        return toolName[..index].ToLowerInvariant();
    }

    private static string Sanitize(string value, int maxLength, string fallback)
    {
        var builder = new StringBuilder(Math.Min(value?.Length ?? 0, maxLength));
        foreach (var character in value ?? "")
        {
            var allowed = char.IsAsciiLetterOrDigit(character) || character is '-' or '_';
            var normalized = allowed ? character : '_';
            if (normalized == '_' && builder.Length > 0 && builder[^1] == '_') continue;
            builder.Append(normalized);
            if (builder.Length == maxLength) break;
        }

        var result = builder.ToString().Trim('_');
        return result.Length == 0 ? fallback : result;
    }
}
