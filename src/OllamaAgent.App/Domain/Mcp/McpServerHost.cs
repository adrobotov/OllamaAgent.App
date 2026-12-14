namespace OllamaAgent.App;

public enum McpServerState { Disconnected, Connecting, Connected, Failed }

/// <summary>What the UI and the tool registry need to know about one configured server.</summary>
public sealed record McpServerStatus(string Name, McpServerState State, int ToolCount = 0, string? Error = null)
{
    public bool IsConnected => State == McpServerState.Connected;
}

/// <summary>
/// Owns the live MCP connections for the whole application.
/// </summary>
/// <remarks>
/// The host lives outside the per-project runtime on purpose: an MCP server is a long-lived process or an
/// authenticated HTTP session, and reconnecting it every time the user switches project would restart the
/// child process and drop the session. The runtime only borrows the tools the host exposes.
/// <para>
/// A failed server is not retried on every call. The host remembers the failure count and refuses to
/// reconnect before a backoff elapses, so a server that cannot start does not turn each model turn into a
/// multi-second timeout.
/// </para>
/// </remarks>
public sealed partial class McpServerHost(IMcpClientFactory factory, IAppLogger? logger = null, TimeSpan? toolTimeout = null) : IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan MinBackoff = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);

    private readonly IAppLogger _logger = logger ?? NullAppLogger.Instance;
    private readonly TimeSpan _toolTimeout = toolTimeout ?? TimeSpan.FromSeconds(Constants.DefaultMcpToolTimeoutSeconds);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    /// <summary>Raised when a server connects, fails or drops, so the UI can refresh its status list.</summary>
    public event EventHandler<McpServerStatus>? StatusChanged;

    /// <summary>Raised when the tool list of a connected server changes and the registry must be rebuilt.</summary>
    public event EventHandler<string>? ServerToolsChanged;

    /// <summary>Snapshot of every server the host knows about.</summary>
    public IReadOnlyList<McpServerStatus> Statuses
    {
        get
        {
            lock (_entries) return _entries.Values.Select(entry => entry.Status).ToArray();
        }
    }

    public McpServerStatus? GetStatus(string serverName)
    {
        lock (_entries) return _entries.TryGetValue(serverName, out var entry) ? entry.Status : null;
    }

    /// <summary>
    /// Makes the host's set of servers match <paramref name="configs"/>: drops the ones that are gone,
    /// connects the new and changed ones. A server that did not change keeps its connection.
    /// </summary>
    public async Task<IReadOnlyList<McpServerStatus>> ApplyAsync(IEnumerable<McpServerConfig> configs, CancellationToken cancellationToken = default)
    {
        var wanted = configs.Where(config => config.Enabled).ToArray();
        var wantedNames = wanted.Select(config => config.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Entry[] removed;
        lock (_entries)
        {
            removed = _entries.Where(pair => !wantedNames.Contains(pair.Key)).Select(pair => pair.Value).ToArray();
            foreach (var entry in removed) _entries.Remove(entry.Config.Name);
        }

        foreach (var entry in removed) await CloseAsync(entry).ConfigureAwait(false);

        foreach (var config in wanted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Entry? existing;
            lock (_entries) _entries.TryGetValue(config.Name, out existing);
            if (existing is not null && existing.Signature == Signature(config) && existing.State == McpServerState.Connected) continue;
            await ConnectAsync(config, cancellationToken).ConfigureAwait(false);
        }

        return Statuses;
    }

    /// <summary>Connects a server (or reuses its live connection) and returns the resulting status.</summary>
    public async Task<McpServerStatus> ConnectAsync(McpServerConfig config, CancellationToken cancellationToken = default)
    {
        var validation = McpServerConfig.Validate(config);
        if (validation is not null)
        {
            var invalid = new McpServerStatus(config.Name, McpServerState.Failed, 0, validation);
            Publish(config, invalid);
            return invalid;
        }

        Entry entry;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_entries)
            {
                if (!_entries.TryGetValue(config.Name, out entry!))
                    entry = _entries[config.Name] = new Entry(config);
            }

            var signature = Signature(config);
            if (entry.Connection is not null && entry.Signature == signature && entry.State == McpServerState.Connected)
                return entry.Status;

            if (entry.Connection is not null && entry.Signature != signature)
                await CloseAsync(entry).ConfigureAwait(false);

            if (entry.NextAttemptAt > DateTimeOffset.UtcNow)
            {
                _logger.Info($"MCP server '{config.Name}' is in backoff until {entry.NextAttemptAt:O}", "mcp");
                return entry.Status;
            }

            entry.Config = config;
            entry.Signature = signature;
            entry.State = McpServerState.Connecting;
            Publish(config, new McpServerStatus(config.Name, McpServerState.Connecting));
        }
        finally
        {
            _gate.Release();
        }

        return await EstablishAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists the tools of a server, connecting it first when needed.</summary>
    public async Task<IReadOnlyList<McpToolDescriptor>> GetToolsAsync(string serverName, McpServerConfig config, CancellationToken cancellationToken = default)
    {
        var connection = await EnsureConnectionAsync(serverName, config, cancellationToken).ConfigureAwait(false);
        if (connection is null) return [];

        try
        {
            using var timeout = CreateTimeout(cancellationToken, config);
            var tools = await connection.ListToolsAsync(timeout.Token).ConfigureAwait(false);
            lock (_entries)
                if (_entries.TryGetValue(serverName, out var entry)) entry.Tools = tools;
            Publish(config, new McpServerStatus(serverName, McpServerState.Connected, tools.Count));
            return tools;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            return [];
        }
    }

    /// <summary>
    /// Calls a tool on a server. A dropped connection is retried once, because a stdio server that exited
    /// (or an HTTP session that expired) is exactly the case the user would otherwise have to fix by hand.
    /// </summary>
    public async Task<McpToolCallResult> CallToolAsync(string serverName, McpServerConfig config, string toolName, string argumentsJson, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var connection = await EnsureConnectionAsync(serverName, config, cancellationToken, forceReconnect: attempt > 1).ConfigureAwait(false);
            if (connection is null) return new McpToolCallResult(true, $"MCP server '{serverName}' is not connected.");

            try
            {
                using var timeout = CreateTimeout(cancellationToken, config);
                return await connection.CallToolAsync(toolName, argumentsJson, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                var message = $"MCP tool '{toolName}' timed out after {Timeout(config).TotalSeconds:0} s.";
                await FailAsync(serverName, config, new TimeoutException(message), cancellationToken).ConfigureAwait(false);
                return new McpToolCallResult(true, message);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt > 1) return new McpToolCallResult(true, ex.Message);
                _logger.Warning($"MCP call failed on '{serverName}', reconnecting: {ex.Message}", "mcp");
                await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Drops one server's connection, e.g. after the user edited its configuration.</summary>
    public async Task DisconnectAsync(string serverName)
    {
        Entry? entry;
        lock (_entries)
        {
            if (!_entries.TryGetValue(serverName, out entry)) return;
            _entries.Remove(serverName);
        }

        await CloseAsync(entry).ConfigureAwait(false);
        StatusChanged?.Invoke(this, new McpServerStatus(serverName, McpServerState.Disconnected));
    }

    /// <summary>
    /// Synchronous fallback for a container that is disposed with <c>Dispose</c>. Shutting a child process
    /// down is asynchronous, so the wait is unavoidable here; it only happens when the application exits.
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Entry[] entries;
        lock (_entries)
        {
            entries = _entries.Values.ToArray();
            _entries.Clear();
        }

        foreach (var entry in entries) await CloseAsync(entry).ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task<IMcpServerConnection?> EnsureConnectionAsync(string serverName, McpServerConfig config, CancellationToken cancellationToken, bool forceReconnect = false)
    {
        Entry? entry;
        lock (_entries) _entries.TryGetValue(serverName, out entry);
        if (forceReconnect && entry is not null)
        {
            await CloseAsync(entry).ConfigureAwait(false);
            lock (_entries)
            {
                entry.State = McpServerState.Disconnected;
                // The caller is a tool call the user is waiting on, so it must not be stopped by the backoff
                // this very call just armed: the retry is the recovery, not a fresh connection attempt.
                entry.NextAttemptAt = DateTimeOffset.MinValue;
            }
        }

        var status = entry is null || forceReconnect || entry.State != McpServerState.Connected
            ? await ConnectAsync(config, cancellationToken).ConfigureAwait(false)
            : entry.Status;

        lock (_entries) return status.IsConnected && _entries.TryGetValue(serverName, out var current) ? current.Connection : null;
    }

    private async Task<McpServerStatus> EstablishAsync(Entry entry, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CreateTimeout(cancellationToken, entry.Config);
            var connection = await factory.ConnectAsync(entry.Config, timeout.Token).ConfigureAwait(false);
            entry.Connection = connection;
            entry.Failures = 0;
            entry.NextAttemptAt = DateTimeOffset.MinValue;
            entry.State = McpServerState.Connected;
            entry.Error = null;
            _logger.Info($"MCP server '{entry.Config.Name}' connected", "mcp");
            var status = new McpServerStatus(entry.Config.Name, McpServerState.Connected);
            Publish(entry.Config, status);
            return status;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return RecordFailure(entry, new TimeoutException($"MCP server '{entry.Config.Name}' did not connect in time."));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return RecordFailure(entry, ex);
        }
    }

    private McpServerStatus RecordFailure(Entry entry, Exception exception)
    {
        entry.Failures++;
        var delay = TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, MinBackoff.Ticks * (1L << Math.Min(entry.Failures - 1, 5))));
        entry.NextAttemptAt = DateTimeOffset.UtcNow + delay;
        entry.State = McpServerState.Failed;
        entry.Error = exception.Message;
        _logger.Warning($"MCP server '{entry.Config.Name}' failed (attempt {entry.Failures}): {exception.Message}", "mcp");
        var status = new McpServerStatus(entry.Config.Name, McpServerState.Failed, 0, exception.Message);
        Publish(entry.Config, status);
        return status;
    }

    private async Task FailAsync(string serverName, McpServerConfig config, Exception exception, CancellationToken cancellationToken)
    {
        Entry? entry;
        lock (_entries) _entries.TryGetValue(serverName, out entry);
        if (entry is null) return;
        if (entry.Connection is not null)
        {
            await CloseAsync(entry).ConfigureAwait(false);
            entry.Connection = null;
        }

        RecordFailure(entry, exception);
        if (!cancellationToken.IsCancellationRequested) ServerToolsChanged?.Invoke(this, serverName);
    }

    private async Task CloseAsync(Entry entry)
    {
        var connection = entry.Connection;
        entry.Connection = null;
        entry.State = McpServerState.Disconnected;
        entry.Tools = [];
        entry.Resources = [];
        entry.Prompts = [];
        if (connection is null) return;
        try { await connection.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) { _logger.Warning($"Disposing MCP connection '{entry.Config.Name}' failed: {ex.Message}", "mcp"); }
    }

    private void Publish(McpServerConfig config, McpServerStatus status)
        => StatusChanged?.Invoke(this, status);

    private CancellationTokenSource CreateTimeout(CancellationToken cancellationToken, McpServerConfig config)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(Timeout(config));
        return source;
    }

    private TimeSpan Timeout(McpServerConfig config)
        => config.TimeoutSeconds is { } seconds and > 0 ? TimeSpan.FromSeconds(seconds) : _toolTimeout;

    /// <summary>
    /// Identity of a configuration for change detection. Record equality compares the collection members by
    /// reference, so a config re-read from the same file would always look different and force a reconnect.
    /// </summary>
    private static string Signature(McpServerConfig config) => string.Join('\u241E',
        config.Name,
        config.Command ?? "",
        config.Url ?? "",
        config.ResolvedTransport.ToString(),
        config.Enabled.ToString(),
        config.TimeoutSeconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
        string.Join('\u241F', config.Args),
        string.Join('\u241F', config.Env.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value)),
        string.Join('\u241F', config.Headers.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value)),
        string.Join('\u241F', config.EnabledTools),
        string.Join('\u241F', config.DisabledTools));

    private sealed class Entry(McpServerConfig config)
    {
        public McpServerConfig Config { get; set; } = config;
        public string Signature { get; set; } = McpServerHost.Signature(config);
        public IMcpServerConnection? Connection { get; set; }
        public IReadOnlyList<McpToolDescriptor> Tools { get; set; } = [];
        public IReadOnlyList<McpResourceDescriptor> Resources { get; set; } = [];
        public IReadOnlyList<McpPromptDescriptor> Prompts { get; set; } = [];
        public McpServerState State { get; set; } = McpServerState.Disconnected;
        public string? Error { get; set; }
        public int Failures { get; set; }
        public DateTimeOffset NextAttemptAt { get; set; }

        public McpServerStatus Status => new(Config.Name, State, Tools.Count, Error);
    }
}
