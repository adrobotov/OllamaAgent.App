using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>One tool an MCP server advertises, in the shape the model needs to see.</summary>
/// <param name="Name">Tool name as the server reports it, before any prefixing.</param>
/// <param name="Description">Description shown to the model; empty when the server sent none.</param>
/// <param name="InputSchema">JSON schema of the arguments, copied from the server's <c>inputSchema</c>.</param>
public sealed record McpToolDescriptor(string Name, string Description, JsonElement InputSchema);

/// <summary>Result of one tool call: the server's text plus whether it reported a failure.</summary>
public sealed record McpToolCallResult(bool IsError, string Text);

/// <summary>One resource a server advertises, in the shape the model needs to see.</summary>
/// <param name="Uri">Resource identifier the server reads back with.</param>
/// <param name="Name">Short name, when the server sent one.</param>
/// <param name="Description">Description shown to the model; empty when the server sent none.</param>
/// <param name="MimeType">Declared content type, e.g. <c>text/markdown</c>; empty when undeclared.</param>
public sealed record McpResourceDescriptor(string Uri, string Name, string Description, string MimeType);

/// <summary>One prompt argument a server declares for a prompt.</summary>
public sealed record McpPromptArgument(string Name, string Description, bool Required);

/// <summary>One prompt a server advertises, with the arguments it accepts.</summary>
public sealed record McpPromptDescriptor(string Name, string Description, IReadOnlyList<McpPromptArgument> Arguments);

/// <summary>Result of one resource read: the server's text plus whether it reported a failure.</summary>
public sealed record McpResourceReadResult(bool IsError, string Text);

/// <summary>Result of one prompt render: the rendered text plus whether it reported a failure.</summary>
public sealed record McpPromptResult(bool IsError, string Text);

/// <summary>
/// A live connection to one MCP server.
/// </summary>
/// <remarks>
/// The interface exists so <see cref="McpServerHost"/> can be exercised without the SDK: the protocol
/// details, the process launch and the HTTP transport stay behind it, and the host keeps only the parts that
/// are worth testing — the connection cache, the retry policy and the state reported to the UI.
/// <para>
/// Resources and prompts are optional server capabilities. A connection whose server does not advertise
/// them returns an empty list rather than throwing, so the host can ask every server the same questions.
/// </para>
/// </remarks>
public interface IMcpServerConnection : IAsyncDisposable
{
    /// <summary>Lists the tools the server currently advertises.</summary>
    Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(CancellationToken cancellationToken);

    /// <summary>Calls one tool with a JSON object of arguments.</summary>
    Task<McpToolCallResult> CallToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken);

    /// <summary>Lists the resources the server advertises; empty when it has none.</summary>
    Task<IReadOnlyList<McpResourceDescriptor>> ListResourcesAsync(CancellationToken cancellationToken);

    /// <summary>Reads one resource by its uri.</summary>
    Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken cancellationToken);

    /// <summary>Lists the prompts the server advertises; empty when it has none.</summary>
    Task<IReadOnlyList<McpPromptDescriptor>> ListPromptsAsync(CancellationToken cancellationToken);

    /// <summary>Renders one prompt with a JSON object of arguments.</summary>
    Task<McpPromptResult> GetPromptAsync(string promptName, string argumentsJson, CancellationToken cancellationToken);
}

/// <summary>Creates connections from configuration; the seam between the host and the MCP SDK.</summary>
public interface IMcpClientFactory
{
    Task<IMcpServerConnection> ConnectAsync(McpServerConfig server, CancellationToken cancellationToken);
}
