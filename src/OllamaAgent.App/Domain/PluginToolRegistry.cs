namespace OllamaAgent.App;

/// <summary>One tool contributed by an <see cref="IToolPlugin"/>, flattened for the registry.</summary>
internal sealed record PluginTool(string Owner, string Description, ToolParameters Parameters, Func<string, CancellationToken, Task<ToolResult>> Handler);

/// <summary>
/// Thread-safe store of plugin-contributed tools.
/// </summary>
/// <remarks>
/// The store is separate from <see cref="AgentTools"/> because the tool set now changes at runtime: an MCP
/// server connects, drops or reconnects while a run may be executing. Keeping the lock, the owner replacement
/// and the collision rules in one small class makes that mutation testable without a whole tool registry.
/// </remarks>
internal sealed class PluginToolRegistry(IAppLogger logger)
{
    private readonly Dictionary<string, PluginTool> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    /// <summary>Raised after the stored set changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_sync) return _tools.Keys.ToArray();
        }
    }

    public bool TryGet(string name, out PluginTool tool)
    {
        lock (_sync) return _tools.TryGetValue(name, out tool!);
    }

    /// <summary>Registers the tools of <paramref name="plugins"/> and returns the names that were added.</summary>
    public IReadOnlyList<string> Add(IEnumerable<IToolPlugin> plugins, Func<string, bool> isBuiltIn)
    {
        var incoming = Flatten(plugins, isBuiltIn);
        var added = new List<string>();
        var changed = false;
        lock (_sync)
        {
            var owners = incoming.Values.Select(tool => tool.Owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in _tools.Where(pair => owners.Contains(pair.Value.Owner)).Select(pair => pair.Key).ToArray())
            {
                _tools.Remove(name);
                changed = true;
            }

            foreach (var (name, tool) in incoming)
            {
                if (_tools.TryGetValue(name, out var existing) && !string.Equals(existing.Owner, tool.Owner, StringComparison.OrdinalIgnoreCase))
                {
                    logger.Warning($"Plugin '{tool.Owner}' tool '{name}' ignored: '{existing.Owner}' already provides it.", "tool");
                    continue;
                }

                _tools[name] = tool;
                added.Add(name);
                changed = true;
            }
        }

        if (changed) Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    /// <summary>Removes every tool of the plugin named <paramref name="owner"/>.</summary>
    public bool Remove(string owner)
    {
        var changed = false;
        lock (_sync)
        {
            foreach (var name in _tools
                .Where(pair => string.Equals(pair.Value.Owner, owner, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Key)
                .ToArray())
            {
                _tools.Remove(name);
                changed = true;
            }
        }

        if (changed) Changed?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    /// <summary>Describes the stored tools that the run selected and the policy allows.</summary>
    public IReadOnlyList<ToolDefinition> Definitions(IEnumerable<string> enabledNames, Func<string, bool> allowed)
    {
        var enabled = enabledNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_sync)
        {
            return _tools
                .Where(pair => enabled.Contains(pair.Key) && allowed(pair.Key))
                .Select(pair => new ToolDefinition("function", new ToolFunction(pair.Key, pair.Value.Description, pair.Value.Parameters)))
                .ToArray();
        }
    }

    private Dictionary<string, PluginTool> Flatten(IEnumerable<IToolPlugin> plugins, Func<string, bool> isBuiltIn)
    {
        var registry = new Dictionary<string, PluginTool>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in plugins)
            foreach (var definition in plugin.Definitions)
            {
                var name = definition.Function.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (isBuiltIn(name))
                {
                    logger.Warning($"Plugin '{plugin.Name}' tool '{name}' ignored: a built-in tool has the same name.", "tool");
                    continue;
                }

                var toolName = name;
                var owner = plugin;
                registry[name] = new PluginTool(
                    plugin.Name,
                    definition.Function.Description,
                    definition.Function.Parameters,
                    (argument, cancellationToken) => owner.ExecuteAsync(toolName, argument, cancellationToken));
            }

        return registry;
    }
}
