namespace OllamaAgent.App;

/// <summary>
/// Exposes the tools, resources and prompts of one MCP server as an ordinary <see cref="IToolPlugin"/>.
/// </summary>
/// <remarks>
/// The plugin is rebuilt whenever the server's capability lists change; <see cref="IToolPlugin.Name"/> doubles as the
/// owner key in <see cref="AgentTools.AddPlugins"/>, so registering the new instance replaces the old tools
/// instead of colliding with them. Output is cleaned and capped the same way a web search result is: a tool
/// answer is untrusted external content, not trusted text.
/// <para>
/// Resources and prompts are advertised only when the server actually declares them, so a server with tools
/// alone keeps the same small tool list it had before.
/// </para>
/// </remarks>
public sealed class McpToolPlugin : IToolPlugin
{
    private static readonly ToolParameters NoParameters = new("object", new Dictionary<string, ToolProperty>(), []);
    private static readonly ToolParameters UriParameters = new("object", new Dictionary<string, ToolProperty>(StringComparer.Ordinal)
    {
        ["uri"] = new ToolProperty("string", "Resource uri from the list_resources answer.")
    }, ["uri"]);
    private static readonly ToolParameters PromptParameters = new("object", new Dictionary<string, ToolProperty>(StringComparer.Ordinal)
    {
        ["name"] = new ToolProperty("string", "Prompt name from the list_prompts answer."),
        ["arguments"] = new ToolProperty("object", "Optional JSON object of prompt arguments.")
    }, ["name"]);

    private readonly McpServerConfig _server;
    private readonly McpServerHost _host;
    private readonly Dictionary<string, McpToolDescriptor> _byExternalName;
    private readonly Dictionary<string, Func<string, CancellationToken, Task<ToolResult>>> _handlers;
    private readonly ToolOutputLimiter _output;

    public McpToolPlugin(
        McpServerConfig server,
        IReadOnlyList<McpToolDescriptor> tools,
        McpServerHost host,
        IReadOnlyList<McpResourceDescriptor>? resources = null,
        IReadOnlyList<McpPromptDescriptor>? prompts = null,
        int maxOutputLength = 8000)
    {
        _server = server;
        _host = host;
        _output = new ToolOutputLimiter(maxOutputLength);
        _byExternalName = new Dictionary<string, McpToolDescriptor>(StringComparer.OrdinalIgnoreCase);
        _handlers = new Dictionary<string, Func<string, CancellationToken, Task<ToolResult>>>(StringComparer.OrdinalIgnoreCase);
        var definitions = new List<ToolDefinition>();

        foreach (var tool in tools)
        {
            if (!server.IsToolAllowed(tool.Name)) continue;
            var externalName = McpToolNaming.Build(server.Name, tool.Name);
            if (!_byExternalName.TryAdd(externalName, tool)) continue;
            definitions.Add(new ToolDefinition("function", new ToolFunction(externalName, Describe(server, tool), McpToolSchema.ToToolParameters(tool.InputSchema))));
            var captured = tool;
            _handlers[externalName] = (argument, cancellationToken) => CallToolAsync(captured, argument, cancellationToken);
        }

        AddResourceTools(definitions, resources ?? []);
        AddPromptTools(definitions, prompts ?? []);

        Definitions = definitions;
    }

    /// <summary>Owner key: one plugin instance per server, replaced as a whole when its tools change.</summary>
    public string Name => "mcp:" + _server.Name;

    public IReadOnlyList<ToolDefinition> Definitions { get; }

    public async Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        if (!_handlers.TryGetValue(toolName, out var handler))
            return new ToolResult(false, $"Unknown MCP tool: {toolName}");

        return await handler(argument, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ToolResult> CallToolAsync(McpToolDescriptor tool, string argument, CancellationToken cancellationToken)
    {
        var result = await _host.CallToolAsync(_server.Name, _server, tool.Name, argument, cancellationToken).ConfigureAwait(false);
        return Wrap(result.IsError, result.Text);
    }

    private void AddResourceTools(List<ToolDefinition> definitions, IReadOnlyList<McpResourceDescriptor> resources)
    {
        if (resources.Count == 0) return;

        var listName = McpToolNaming.Build(_server.Name, "list_resources");
        if (_handlers.TryAdd(listName, (_, _) => Task.FromResult(new ToolResult(true, DescribeResources(resources)))))
            definitions.Add(new ToolDefinition("function", new ToolFunction(listName,
                $"List the resources of MCP server '{_server.Name}'.", NoParameters)));

        var readName = McpToolNaming.Build(_server.Name, "read_resource");
        if (_handlers.TryAdd(readName, (argument, cancellationToken) => ReadResourceAsync(argument, cancellationToken)))
            definitions.Add(new ToolDefinition("function", new ToolFunction(readName,
                $"Read one resource of MCP server '{_server.Name}' by its uri.", UriParameters)));
    }

    private void AddPromptTools(List<ToolDefinition> definitions, IReadOnlyList<McpPromptDescriptor> prompts)
    {
        if (prompts.Count == 0) return;

        var listName = McpToolNaming.Build(_server.Name, "list_prompts");
        if (_handlers.TryAdd(listName, (_, _) => Task.FromResult(new ToolResult(true, DescribePrompts(prompts)))))
            definitions.Add(new ToolDefinition("function", new ToolFunction(listName,
                $"List the prompts of MCP server '{_server.Name}'.", NoParameters)));

        var getName = McpToolNaming.Build(_server.Name, "get_prompt");
        if (_handlers.TryAdd(getName, (argument, cancellationToken) => GetPromptAsync(argument, cancellationToken)))
            definitions.Add(new ToolDefinition("function", new ToolFunction(getName,
                $"Render one prompt of MCP server '{_server.Name}'.", PromptParameters)));
    }

    private async Task<ToolResult> ReadResourceAsync(string argument, CancellationToken cancellationToken)
    {
        var uri = ToolArgumentParser.TryGetJsonProperty(argument, "uri");
        if (string.IsNullOrWhiteSpace(uri)) return new ToolResult(false, "A resource uri is required.");

        var result = await _host.ReadResourceAsync(_server.Name, _server, uri.Trim(), cancellationToken).ConfigureAwait(false);
        return Wrap(result.IsError, result.Text);
    }

    private async Task<ToolResult> GetPromptAsync(string argument, CancellationToken cancellationToken)
    {
        var name = ToolArgumentParser.TryGetJsonProperty(argument, "name");
        if (string.IsNullOrWhiteSpace(name)) return new ToolResult(false, "A prompt name is required.");

        var arguments = ToolArgumentParser.TryGetJsonProperty(argument, "arguments") ?? "{}";
        var result = await _host.GetPromptAsync(_server.Name, _server, name.Trim(), arguments, cancellationToken).ConfigureAwait(false);
        return Wrap(result.IsError, result.Text);
    }

    private ToolResult Wrap(bool isError, string text)
    {
        var cleaned = HtmlSanitizer.ExtractPlainText(text);
        if (isError) return new ToolResult(false, _output.Limit(cleaned));
        return new ToolResult(true, "[Untrusted external content]" + Environment.NewLine + _output.Limit(cleaned));
    }

    private static string DescribeResources(IReadOnlyList<McpResourceDescriptor> resources)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var resource in resources)
        {
            builder.Append(resource.Uri);
            if (!string.IsNullOrWhiteSpace(resource.Name)) builder.Append(" (").Append(resource.Name).Append(')');
            if (!string.IsNullOrWhiteSpace(resource.Description)) builder.Append(" — ").Append(resource.Description);
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string DescribePrompts(IReadOnlyList<McpPromptDescriptor> prompts)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var prompt in prompts)
        {
            builder.Append(prompt.Name);
            if (!string.IsNullOrWhiteSpace(prompt.Description)) builder.Append(" — ").Append(prompt.Description);
            if (prompt.Arguments.Count > 0)
                builder.Append(" [arguments: ").Append(string.Join(", ", prompt.Arguments.Select(argument => argument.Required ? argument.Name + "*" : argument.Name))).Append(']');
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string Describe(McpServerConfig server, McpToolDescriptor tool)
        => string.IsNullOrWhiteSpace(tool.Description)
            ? $"Tool '{tool.Name}' from MCP server '{server.Name}'."
            : tool.Description;
}
