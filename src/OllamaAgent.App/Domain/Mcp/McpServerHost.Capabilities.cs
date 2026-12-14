namespace OllamaAgent.App;

/// <summary>Resources and prompts of a connected server; kept apart from the connection lifecycle.</summary>
public sealed partial class McpServerHost
{
    /// <summary>
    /// Lists the resources of a server, caching the answer for the life of the connection. A server without
    /// resources answers with an empty list, so callers never have to ask twice.
    /// </summary>
    public async Task<IReadOnlyList<McpResourceDescriptor>> GetResourcesAsync(string serverName, McpServerConfig config, CancellationToken cancellationToken = default)
    {
        var connection = await EnsureConnectionAsync(serverName, config, cancellationToken).ConfigureAwait(false);
        if (connection is null) return [];

        try
        {
            using var timeout = CreateTimeout(cancellationToken, config);
            var resources = await connection.ListResourcesAsync(timeout.Token).ConfigureAwait(false);
            lock (_entries)
                if (_entries.TryGetValue(serverName, out var entry)) entry.Resources = resources;
            return resources;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            return [];
        }
    }

    /// <summary>Lists the prompts of a server, caching the answer for the life of the connection.</summary>
    public async Task<IReadOnlyList<McpPromptDescriptor>> GetPromptsAsync(string serverName, McpServerConfig config, CancellationToken cancellationToken = default)
    {
        var connection = await EnsureConnectionAsync(serverName, config, cancellationToken).ConfigureAwait(false);
        if (connection is null) return [];

        try
        {
            using var timeout = CreateTimeout(cancellationToken, config);
            var prompts = await connection.ListPromptsAsync(timeout.Token).ConfigureAwait(false);
            lock (_entries)
                if (_entries.TryGetValue(serverName, out var entry)) entry.Prompts = prompts;
            return prompts;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            return [];
        }
    }

    /// <summary>Reads one resource of a server, retrying once after a dropped connection.</summary>
    public async Task<McpResourceReadResult> ReadResourceAsync(string serverName, McpServerConfig config, string uri, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var connection = await EnsureConnectionAsync(serverName, config, cancellationToken, forceReconnect: attempt > 1).ConfigureAwait(false);
            if (connection is null) return new McpResourceReadResult(true, $"MCP server '{serverName}' is not connected.");

            try
            {
                using var timeout = CreateTimeout(cancellationToken, config);
                return await connection.ReadResourceAsync(uri, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new McpResourceReadResult(true, $"MCP resource '{uri}' timed out after {Timeout(config).TotalSeconds:0} s.");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt > 1) return new McpResourceReadResult(true, ex.Message);
                _logger.Warning($"MCP resource read failed on '{serverName}', reconnecting: {ex.Message}", "mcp");
                await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Renders one prompt of a server, retrying once after a dropped connection.</summary>
    public async Task<McpPromptResult> GetPromptAsync(string serverName, McpServerConfig config, string promptName, string argumentsJson, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var connection = await EnsureConnectionAsync(serverName, config, cancellationToken, forceReconnect: attempt > 1).ConfigureAwait(false);
            if (connection is null) return new McpPromptResult(true, $"MCP server '{serverName}' is not connected.");

            try
            {
                using var timeout = CreateTimeout(cancellationToken, config);
                return await connection.GetPromptAsync(promptName, argumentsJson, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new McpPromptResult(true, $"MCP prompt '{promptName}' timed out after {Timeout(config).TotalSeconds:0} s.");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt > 1) return new McpPromptResult(true, ex.Message);
                _logger.Warning($"MCP prompt render failed on '{serverName}', reconnecting: {ex.Message}", "mcp");
                await FailAsync(serverName, config, ex, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
