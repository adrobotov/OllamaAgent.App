namespace OllamaAgent.App;

/// <summary>
/// Stable extension point for contributing additional tools without editing the built-in
/// <see cref="AgentTools"/> registry. A plugin declares the tool definitions the model should see
/// (name, description and JSON schema) and executes them by name.
/// </summary>
/// <remarks>
/// Plugin tools obey the same <see cref="ToolPolicy"/> as built-in tools: a plugin tool is only visible
/// and executable while its name is listed in <see cref="ToolPolicy.EnabledTools"/>, so registering a
/// plugin does not silently widen the attack surface. Names that collide with a built-in tool are ignored.
/// </remarks>
public interface IToolPlugin
{
    /// <summary>Human-readable plugin name, used for logging and diagnostics.</summary>
    string Name { get; }

    /// <summary>Tool definitions contributed by this plugin.</summary>
    IReadOnlyList<ToolDefinition> Definitions { get; }

    /// <summary>Executes one of the tools declared in <see cref="Definitions"/>.</summary>
    Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken);
}
