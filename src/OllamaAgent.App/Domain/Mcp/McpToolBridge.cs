namespace OllamaAgent.App;

/// <summary>
/// Turns the connected MCP servers into plugins the tool registry can consume.
/// </summary>
/// <remarks>
/// The bridge owns no connection of its own: it asks <see cref="McpServerHost"/> for the tool list of each
/// server and publishes one <see cref="McpToolPlugin"/> per server. A server that failed to connect contributes
/// no plugin, so the model never sees a tool that cannot run. When a server drops and reconnects, the bridge
/// rebuilds that plugin and raises <see cref="Changed"/> so every live runtime refreshes its registry.
/// </remarks>
public sealed class McpToolBridge : IDisposable, IAsyncDisposable
{
    private readonly McpServerHost _host;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, McpToolPlugin> _plugins = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<McpServerConfig> _configs = [];
    private bool _disposed;

    public McpToolBridge(McpServerHost host, IAppLogger? logger = null)
    {
        _host = host;
        _logger = logger ?? NullAppLogger.Instance;
        _host.ServerToolsChanged += OnServerToolsChanged;
    }

    /// <summary>Raised after the plugin set changed; listeners re-register <see cref="Plugins"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>Current plugins, one per connected server that advertises at least one usable tool.</summary>
    public IReadOnlyList<IToolPlugin> Plugins
    {
        get
        {
            lock (_plugins) return _plugins.Values.ToArray();
        }
    }

    /// <summary>
    /// Applies a new configuration: connects the servers, drops the gone ones and rebuilds plugins.
    /// <paramref name="policy"/> gates remote servers: a server over the network is skipped unless the
    /// policy allows remote MCP and the endpoint is https (or plain http on the loopback interface).
    /// </summary>
    public async Task LoadAsync(IEnumerable<McpServerConfig> configs, ToolPolicy? policy = null, CancellationToken cancellationToken = default)
    {
        var selected = new List<McpServerConfig>();
        foreach (var config in configs.Where(config => config.Enabled))
        {
            var violation = RemotePolicyViolation(config, policy);
            if (violation is null) selected.Add(config);
            else _logger.Warning($"MCP server '{config.Name}' skipped: {violation}", "mcp");
        }

        _configs = selected;
        await _host.ApplyAsync(_configs, cancellationToken).ConfigureAwait(false);
        await RebuildAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The reason a remote server is refused, or null when the policy allows it.</summary>
    private static string? RemotePolicyViolation(McpServerConfig config, ToolPolicy? policy)
    {
        if (!config.IsRemote) return null;
        if (policy is { AllowNetwork: false }) return "network access is disabled by tool policy";
        if (policy is { AllowRemoteMcp: false }) return "remote MCP servers are disabled by tool policy";
        if (!Uri.TryCreate(config.ResolveUrl(Environment.GetEnvironmentVariable), UriKind.Absolute, out var uri))
            return "the server url is not absolute";
        return uri.Scheme == Uri.UriSchemeHttps || McpServerConfig.IsLoopback(uri) ? null : "remote servers must use https";
    }

    /// <summary>Re-reads the tool list of every connected server, e.g. after the user pressed refresh.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        foreach (var config in _configs) await _host.DisconnectAsync(config.Name).ConfigureAwait(false);
        await _host.ApplyAsync(_configs, cancellationToken).ConfigureAwait(false);
        await RebuildAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _host.ServerToolsChanged -= OnServerToolsChanged;
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task RebuildAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rebuilt = new Dictionary<string, McpToolPlugin>(StringComparer.OrdinalIgnoreCase);
            foreach (var config in _configs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tools = await _host.GetToolsAsync(config.Name, config, cancellationToken).ConfigureAwait(false);
                var resources = await _host.GetResourcesAsync(config.Name, config, cancellationToken).ConfigureAwait(false);
                var prompts = await _host.GetPromptsAsync(config.Name, config, cancellationToken).ConfigureAwait(false);
                if (tools.Count == 0 && resources.Count == 0 && prompts.Count == 0) continue;
                var plugin = new McpToolPlugin(config, tools, _host, resources, prompts);
                if (plugin.Definitions.Count == 0) continue;
                rebuilt[config.Name] = plugin;
                _logger.Info($"MCP server '{config.Name}' exposes {plugin.Definitions.Count} tool(s), {resources.Count} resource(s), {prompts.Count} prompt(s)", "mcp");
            }

            lock (_plugins)
            {
                _plugins.Clear();
                foreach (var pair in rebuilt) _plugins[pair.Key] = pair.Value;
            }
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnServerToolsChanged(object? sender, string serverName)
    {
        // The host raises this from a tool call, so the rebuild must not block the caller: the model already
        // received its answer. The registry picks the new tool list up on the next turn.
        _ = Task.Run(async () =>
        {
            try { await RebuildAsync(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _logger.Warning($"Rebuilding MCP plugins after '{serverName}' changed failed: {ex.Message}", "mcp"); }
        });
    }
}
