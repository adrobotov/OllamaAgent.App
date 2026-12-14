using System.Text;
using System.Text.RegularExpressions;

namespace OllamaAgent.App;

/// <summary>How an MCP server is reached.</summary>
public enum McpTransportKind
{
    /// <summary>The application launches the server as a child process and speaks over its stdio.</summary>
    Stdio,

    /// <summary>A remote server reachable over Streamable HTTP, the current default for HTTP MCP.</summary>
    StreamableHttp,

    /// <summary>A remote server reachable over the legacy SSE transport.</summary>
    Sse
}

/// <summary>
/// OAuth 2.1 credentials for a remote MCP server, as declared in the <c>oauth</c> block of the server entry.
/// </summary>
/// <remarks>
/// Every value may carry a <c>${VAR}</c> placeholder, so a client secret never has to be written into the
/// configuration file. When <see cref="ClientId"/> is null the SDK falls back to dynamic client registration
/// (RFC 7591); when <see cref="RedirectUri"/> is null it uses a loopback address on the machine.
/// </remarks>
/// <param name="ClientId">Registered client id, or null to ask the server to register one.</param>
/// <param name="ClientSecret">Client secret for confidential clients; usually a <c>${VAR}</c> placeholder.</param>
/// <param name="Scopes">Scopes to request; empty lets the server's protected-resource metadata decide.</param>
/// <param name="RedirectUri">Where the authorization code comes back to; null means a loopback address.</param>
public sealed record McpOAuthConfig(
    string? ClientId = null,
    string? ClientSecret = null,
    IReadOnlyList<string>? Scopes = null,
    string? RedirectUri = null)
{
    public IReadOnlyList<string> Scopes { get; init; } = Scopes ?? [];

    /// <summary>Expands <c>${VAR}</c> placeholders in every value; used at connect time, never at save time.</summary>
    public McpOAuthConfig Resolve(Func<string, string?> lookup) => new(
        ClientId is null ? null : McpServerConfig.Expand(ClientId, lookup),
        ClientSecret is null ? null : McpServerConfig.Expand(ClientSecret, lookup),
        Scopes.Select(scope => McpServerConfig.Expand(scope, lookup)).ToArray(),
        RedirectUri is null ? null : McpServerConfig.Expand(RedirectUri, lookup));
}

/// <summary>
/// One entry of the MCP configuration: how to reach a server and which of its tools the agent may use.
/// </summary>
/// <remarks>
/// The record mirrors the portable <c>mcpServers</c> shape shared by Claude Desktop and VS Code, so an
/// existing configuration file can be reused without editing it. <see cref="Transport"/> is optional in the
/// file and inferred from the fields that are present: a <c>url</c> means a remote server, a <c>command</c>
/// means a child process. Secrets stay out of this record: <see cref="Env"/>, <see cref="Headers"/> and
/// <see cref="OAuth"/> hold <c>${VAR}</c> placeholders that are expanded at connect time, never at save time.
/// </remarks>
public sealed record McpServerConfig(
    string Name,
    string? Command = null,
    IReadOnlyList<string>? Args = null,
    IReadOnlyDictionary<string, string>? Env = null,
    string? WorkingDirectory = null,
    string? Url = null,
    IReadOnlyDictionary<string, string>? Headers = null,
    McpTransportKind? Transport = null,
    bool Enabled = true,
    IReadOnlyList<string>? EnabledTools = null,
    IReadOnlyList<string>? DisabledTools = null,
    int? TimeoutSeconds = null,
    McpOAuthConfig? OAuth = null)
{
    public IReadOnlyList<string> Args { get; init; } = Args ?? [];
    public IReadOnlyDictionary<string, string> Env { get; init; } = Env ?? new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Headers { get; init; } = Headers ?? new Dictionary<string, string>();
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? [];
    public IReadOnlyList<string> DisabledTools { get; init; } = DisabledTools ?? [];

    /// <summary>The transport this server uses, inferred from its fields when the file does not say.</summary>
    public McpTransportKind ResolvedTransport => Transport
        ?? (!string.IsNullOrWhiteSpace(Url) ? McpTransportKind.StreamableHttp : McpTransportKind.Stdio);

    /// <summary>True when the server is reached over the network rather than by launching a process.</summary>
    public bool IsRemote => ResolvedTransport is McpTransportKind.StreamableHttp or McpTransportKind.Sse;

    /// <summary>
    /// True when the server is usable: it has a name and either the command or the url its transport needs.
    /// </summary>
    public bool IsValid
        => !string.IsNullOrWhiteSpace(Name)
            && (IsRemote ? !string.IsNullOrWhiteSpace(Url) : !string.IsNullOrWhiteSpace(Command));

    /// <summary>The tool names the agent may call, or null when the file restricts nothing.</summary>
    public IReadOnlyList<string>? ToolFilter => EnabledTools.Count == 0 && DisabledTools.Count == 0
        ? null
        : EnabledTools.Count > 0 ? EnabledTools : DisabledTools;

    /// <summary>Whether a tool of this server passes the per-server filter of the configuration file.</summary>
    public bool IsToolAllowed(string toolName)
        => EnabledTools.Count > 0
            ? EnabledTools.Contains(toolName, StringComparer.OrdinalIgnoreCase)
            : !DisabledTools.Contains(toolName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Rejects a server whose name would collide with another entry or with a built-in tool.</summary>
    public static string? ValidateName(string? name)
        => string.IsNullOrWhiteSpace(name)
            ? "Server name is required."
            : name.Any(character => char.IsWhiteSpace(character) || character is '"' or '\\' or '/')
                ? "Server name must not contain whitespace, quotes, backslashes or slashes."
                : null;

    /// <summary>Rejects a configuration that cannot be connected to.</summary>
    public static string? Validate(McpServerConfig server)
    {
        var nameError = ValidateName(server.Name);
        if (nameError is not null) return nameError;
        if (server.IsRemote)
        {
            if (!Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return $"Server '{server.Name}' needs an absolute http or https url.";
            if (server.OAuth is not null && server.OAuth.Scopes.Any(string.IsNullOrWhiteSpace))
                return $"Server '{server.Name}' has an empty OAuth scope.";
            return null;
        }

        if (server.OAuth is not null)
            return $"Server '{server.Name}' declares OAuth but is not a remote server.";

        return string.IsNullOrWhiteSpace(server.Command)
            ? $"Server '{server.Name}' needs a command to launch."
            : null;
    }

    /// <summary>Whether the url points at the local machine, where plain http is acceptable.</summary>
    public static bool IsLoopback(Uri uri)
        => uri.Host is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    /// <summary>Expands <c>${VAR}</c> and <c>${VAR:-default}</c> placeholders in every value of <see cref="Env"/>.</summary>
    public IReadOnlyDictionary<string, string> ResolveEnv(Func<string, string?> lookup)
        => ExpandAll(Env, lookup);

    /// <summary>Expands placeholders in the request headers sent to a remote server.</summary>
    public IReadOnlyDictionary<string, string> ResolveHeaders(Func<string, string?> lookup)
        => ExpandAll(Headers, lookup);

    /// <summary>Expands placeholders in the url; a malformed url is returned unchanged so validation reports it.</summary>
    public string? ResolveUrl(Func<string, string?> lookup)
        => string.IsNullOrWhiteSpace(Url) ? Url : Expand(Url, lookup);

    /// <summary>Expands placeholders in the OAuth block; a server without OAuth is returned unchanged.</summary>
    public McpServerConfig ResolveOAuth(Func<string, string?> lookup)
        => OAuth is null ? this : this with { OAuth = OAuth.Resolve(lookup) };

    private static IReadOnlyDictionary<string, string> ExpandAll(IReadOnlyDictionary<string, string> values, Func<string, string?> lookup)
        => values.ToDictionary(pair => pair.Key, pair => Expand(pair.Value, lookup), StringComparer.Ordinal);

    private static readonly Regex Placeholder = new(@"\$\{([A-Za-z_][A-Za-z0-9_]*)(?::-([^}]*))?\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Replaces <c>${VAR}</c> with the environment value and <c>${VAR:-fallback}</c> with the fallback when
    /// the variable is unset or empty. An unknown placeholder without a fallback becomes an empty string, so a
    /// missing credential degrades to an unauthenticated request instead of leaking the literal text.
    /// </summary>
    internal static string Expand(string value, Func<string, string?> lookup)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOf('$') < 0) return value;
        var builder = new StringBuilder(value.Length);
        var last = 0;
        foreach (Match match in Placeholder.Matches(value))
        {
            builder.Append(value, last, match.Index - last);
            var resolved = lookup(match.Groups[1].Value);
            builder.Append(string.IsNullOrWhiteSpace(resolved) ? match.Groups[2].Value : resolved);
            last = match.Index + match.Length;
        }

        builder.Append(value, last, value.Length - last);
        return builder.ToString();
    }
}
