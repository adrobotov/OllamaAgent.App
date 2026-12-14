using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

/// <summary>
/// Reads and writes the MCP server configuration in the portable <c>mcpServers</c> shape.
/// </summary>
/// <remarks>
/// Two files are read: the application-wide one and the per-project one, with the project winning on a name
/// collision so a repository can pin the servers it needs without editing the global file. A corrupt file is
/// moved aside instead of blocking startup, following <see cref="ProjectStore"/>: the alternative is an agent
/// that refuses to start because someone hand-edited a JSON file.
/// </remarks>
public static class McpConfigStore
{
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Reads both configuration files and merges them, project entries replacing global ones by name.</summary>
    public static async Task<IReadOnlyList<McpServerConfig>> LoadAsync(string globalPath, string? projectPath = null, CancellationToken cancellationToken = default)
    {
        var merged = new Dictionary<string, McpServerConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in await ReadAsync(globalPath, cancellationToken).ConfigureAwait(false)) merged[server.Name] = server;
        if (!string.IsNullOrWhiteSpace(projectPath) && File.Exists(projectPath))
            foreach (var server in await ReadAsync(projectPath, cancellationToken).ConfigureAwait(false)) merged[server.Name] = server;

        return merged.Values.ToArray();
    }

    /// <summary>Writes the server list back to the portable format, dropping entries that cannot be connected to.</summary>
    public static async Task SaveAsync(string path, IEnumerable<McpServerConfig> servers, CancellationToken cancellationToken = default)
    {
        var entries = new Dictionary<string, McpServerFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in servers.Where(server => server.IsValid))
            entries[server.Name] = McpServerFileEntry.From(server);
        await AtomicFileStore.WriteAsync(path, new McpConfigFile { McpServers = entries }, WriteOptions, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<McpServerConfig>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return [];
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var document = JsonSerializer.Deserialize<McpConfigFile>(json, ReadOptions);
            if (document?.McpServers is null) return [];
            return document.McpServers
                .Select(pair => pair.Value.ToServer(pair.Key))
                .Where(server => server.IsValid)
                .ToArray();
        }
        catch (JsonException) { Quarantine(path); return []; }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static void Quarantine(string path)
    {
        try { File.Move(path, path + ".corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed record McpConfigFile
{
    [JsonPropertyName("mcpServers")]
    public Dictionary<string, McpServerFileEntry>? McpServers { get; init; }
}

/// <summary>
/// The on-disk shape of one server entry. It exists so the file keeps the field names other MCP hosts use
/// (<c>cwd</c>, <c>tools</c>, <c>type</c> as a string, <c>timeout</c> in seconds) while the domain record stays
/// typed and free of those aliases.
/// </summary>
internal sealed record McpServerFileEntry
{
    public string? Type { get; init; }
    public string? Command { get; init; }
    public string[]? Args { get; init; }
    public Dictionary<string, string>? Env { get; init; }
    public string? Cwd { get; init; }
    public string? Url { get; init; }
    public Dictionary<string, string>? Headers { get; init; }
    public bool Disabled { get; init; }
    public string[]? Tools { get; init; }
    public string[]? EnabledTools { get; init; }
    public string[]? DisabledTools { get; init; }
    public int? Timeout { get; init; }
    public McpOAuthFileEntry? OAuth { get; init; }

    public McpServerConfig ToServer(string name) => new(
        name.Trim(),
        Command,
        Args ?? [],
        Env ?? new Dictionary<string, string>(),
        Cwd,
        Url,
        Headers ?? new Dictionary<string, string>(),
        ParseTransport(Type),
        !Disabled,
        ParseAllowList(EnabledTools ?? Tools),
        DisabledTools ?? [],
        Timeout,
        OAuth?.ToConfig());

    public static McpServerFileEntry From(McpServerConfig server) => new()
    {
        Type = server.ResolvedTransport switch
        {
            McpTransportKind.StreamableHttp => "streamable-http",
            McpTransportKind.Sse => "sse",
            _ => "stdio"
        },
        Command = server.Command,
        Args = server.Args.ToArray(),
        Env = server.Env.Count > 0 ? new Dictionary<string, string>(server.Env) : null,
        Cwd = server.WorkingDirectory,
        Url = server.Url,
        Headers = server.Headers.Count > 0 ? new Dictionary<string, string>(server.Headers) : null,
        Disabled = !server.Enabled,
        Tools = server.EnabledTools.Count > 0 ? server.EnabledTools.ToArray() : null,
        DisabledTools = server.DisabledTools.Count > 0 ? server.DisabledTools.ToArray() : null,
        Timeout = server.TimeoutSeconds,
        OAuth = McpOAuthFileEntry.From(server.OAuth)
    };

    private static McpTransportKind? ParseTransport(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "stdio" => McpTransportKind.Stdio,
            "sse" => McpTransportKind.Sse,
            "http" or "streamable-http" or "streamablehttp" => McpTransportKind.StreamableHttp,
            _ => null
        };

    /// <summary>A wildcard allowlist means "everything", which the domain record represents as no filter.</summary>
    private static string[] ParseAllowList(string[]? tools)
        => tools is { Length: > 0 } && tools.Any(tool => tool == "*") ? [] : tools ?? [];
}

/// <summary>The on-disk shape of the <c>oauth</c> block of one server entry.</summary>
internal sealed record McpOAuthFileEntry
{
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }
    public string[]? Scopes { get; init; }
    public string? RedirectUri { get; init; }

    public McpOAuthConfig ToConfig() => new(ClientId, ClientSecret, Scopes ?? [], RedirectUri);

    public static McpOAuthFileEntry? From(McpOAuthConfig? oauth) => oauth is null
        ? null
        : new McpOAuthFileEntry
        {
            ClientId = oauth.ClientId,
            ClientSecret = oauth.ClientSecret,
            Scopes = oauth.Scopes.Count > 0 ? oauth.Scopes.ToArray() : null,
            RedirectUri = oauth.RedirectUri
        };
}
