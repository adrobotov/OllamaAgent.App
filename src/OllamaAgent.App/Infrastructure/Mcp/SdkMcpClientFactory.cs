using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace OllamaAgent.App;

/// <summary>
/// The only place that touches the MCP SDK. Everything above it works with <see cref="IMcpServerConnection"/>.
/// </summary>
/// <remarks>
/// The environment of a stdio server is built from <see cref="StdioClientTransportOptions.GetDefaultEnvironmentVariables"/>
/// instead of the parent process: a server started by the agent must not inherit API keys, proxy settings and
/// the rest of the user's shell environment. The configuration adds only what the server explicitly needs.
/// <para>
/// A remote server with an <c>oauth</c> block authenticates through the SDK's OAuth 2.1 client. The
/// authorization redirect is served by <see cref="LoopbackOAuthCallbackHandler"/>; the SDK still owns the
/// authorization request, the PKCE challenge and the token exchange.
/// </para>
/// </remarks>
public sealed class SdkMcpClientFactory(IAppLogger? logger = null, LoopbackOAuthCallbackHandler? oauth = null) : IMcpClientFactory
{
    private readonly IAppLogger _logger = logger ?? NullAppLogger.Instance;
    private readonly LoopbackOAuthCallbackHandler _oauth = oauth ?? new LoopbackOAuthCallbackHandler(logger: logger);

    public async Task<IMcpServerConnection> ConnectAsync(McpServerConfig server, CancellationToken cancellationToken)
    {
        var transport = CreateTransport(server);
        var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new SdkConnection(client);
    }

    private IClientTransport CreateTransport(McpServerConfig server)
        => server.IsRemote ? CreateHttpTransport(server) : CreateStdioTransport(server);

    /// <summary>
    /// Builds the stdio transport options. The environment is the curated default set plus what the
    /// configuration explicitly asks for, never the parent process environment.
    /// </summary>
    internal static StdioClientTransportOptions BuildStdioOptions(McpServerConfig server, Func<string, string?>? lookup = null)
    {
        var resolve = lookup ?? Environment.GetEnvironmentVariable;
        var environment = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
        foreach (var pair in server.ResolveEnv(resolve)) environment[pair.Key] = pair.Value;
        return new StdioClientTransportOptions
        {
            Name = server.Name,
            Command = server.Command!,
            Arguments = server.Args.ToList(),
            WorkingDirectory = server.WorkingDirectory,
            EnvironmentVariables = environment,
            InheritEnvironmentVariables = false,
            ShutdownTimeout = TimeSpan.FromSeconds(5),
            StandardErrorLines = null
        };
    }

    /// <summary>
    /// Builds the HTTP transport options. A server whose configuration does not name a transport is probed
    /// (AutoDetect), because a URL alone does not say whether the endpoint speaks Streamable HTTP or SSE.
    /// </summary>
    internal static HttpClientTransportOptions BuildHttpOptions(McpServerConfig server, Func<string, string?>? lookup = null, LoopbackOAuthCallbackHandler? oauth = null)
    {
        var resolve = lookup ?? Environment.GetEnvironmentVariable;
        var headers = server.ResolveHeaders(resolve);
        return new HttpClientTransportOptions
        {
            Name = server.Name,
            Endpoint = new Uri(server.ResolveUrl(resolve)!),
            TransportMode = server.Transport switch
            {
                McpTransportKind.Sse => HttpTransportMode.Sse,
                McpTransportKind.StreamableHttp => HttpTransportMode.StreamableHttp,
                _ => HttpTransportMode.AutoDetect
            },
            AdditionalHeaders = headers.Count > 0 ? new Dictionary<string, string>(headers) : null,
            ConnectionTimeout = TimeSpan.FromSeconds(Math.Max(5, server.TimeoutSeconds ?? Constants.DefaultMcpToolTimeoutSeconds)),
            OAuth = server.OAuth is null ? null : BuildOAuthOptions(server.ResolveOAuth(resolve).OAuth!, oauth)
        };
    }

    /// <summary>
    /// Maps the configuration's <c>oauth</c> block to the SDK options. A null client id leaves the choice to the
    /// SDK, which registers a client dynamically (RFC 7591) when the server offers that.
    /// </summary>
    private static ClientOAuthOptions BuildOAuthOptions(McpOAuthConfig config, LoopbackOAuthCallbackHandler? handler)
        => new()
        {
            // The SDK requires a redirect uri; without one, use a free loopback port on this machine.
            RedirectUri = config.RedirectUri is null ? FreeLoopbackUri() : new Uri(config.RedirectUri),
            ClientId = config.ClientId,
            ClientSecret = config.ClientSecret,
            Scopes = config.Scopes.Count > 0 ? config.Scopes.ToList() : null,
            AuthorizationCallbackHandler = handler is null ? null : handler.HandleAsync
        };

    /// <summary>Reserves a free loopback port and returns the redirect uri that points at it.</summary>
    private static Uri FreeLoopbackUri()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new Uri($"http://127.0.0.1:{port}/callback");
    }

    private IClientTransport CreateStdioTransport(McpServerConfig server)
    {
        var options = BuildStdioOptions(server);
        return new StdioClientTransport(options, LoggerFactory(server.Name));
    }

    private IClientTransport CreateHttpTransport(McpServerConfig server)
        => new HttpClientTransport(BuildHttpOptions(server, oauth: _oauth), LoggerFactory(server.Name));

    private ILoggerFactory LoggerFactory(string serverName) => new AppLoggerFactory(_logger, serverName);

    /// <summary>
    /// Minimal <see cref="ILoggerFactory"/>: the SDK only needs a factory to log transport diagnostics, and
    /// the logging package behind it is not a dependency we want to add.
    /// </summary>
    private sealed class AppLoggerFactory(IAppLogger logger, string serverName) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => new StderrLogger(logger, serverName, categoryName);

        public void AddProvider(ILoggerProvider provider) { }

        public void Dispose() { }
    }

    private sealed class StderrLogger(IAppLogger logger, string serverName, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => logger.Warning($"MCP '{serverName}' [{category}]: {formatter(state, exception)}", "mcp");
    }

    private sealed class SdkConnection(McpClient client) : IMcpServerConnection
    {
        public async Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(CancellationToken cancellationToken)
        {
            var tools = await client.ListToolsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return tools
                .Select(tool => new McpToolDescriptor(tool.Name, tool.Description ?? "", tool.JsonSchema))
                .ToArray();
        }

        public async Task<McpToolCallResult> CallToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
        {
            var result = await client.CallToolAsync(toolName, ParseArguments(argumentsJson), cancellationToken: cancellationToken).ConfigureAwait(false);
            var text = string.Join(Environment.NewLine,
                (result.Content ?? []).OfType<TextContentBlock>().Select(block => block.Text));
            return new McpToolCallResult(result.IsError is true, text);
        }

        public async Task<IReadOnlyList<McpResourceDescriptor>> ListResourcesAsync(CancellationToken cancellationToken)
        {
            try
            {
                var resources = await client.ListResourcesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                return resources
                    .Select(resource => new McpResourceDescriptor(
                        resource.Uri?.ToString() ?? "",
                        resource.Name ?? "",
                        resource.Description ?? "",
                        resource.MimeType ?? ""))
                    .Where(resource => resource.Uri.Length > 0)
                    .ToArray();
            }
            catch (Exception)
            {
                // The server does not implement resources, or the call failed; an empty list is the honest answer.
                return [];
            }
        }

        public async Task<McpResourceReadResult> ReadResourceAsync(string uri, CancellationToken cancellationToken)
        {
            try
            {
                var result = await client.ReadResourceAsync(new Uri(uri), cancellationToken: cancellationToken).ConfigureAwait(false);
                var parts = new List<string>();
                foreach (var content in result.Contents ?? [])
                {
                    switch (content)
                    {
                        case TextResourceContents text:
                            parts.Add(text.Text ?? "");
                            break;
                        case BlobResourceContents blob:
                            parts.Add($"[binary resource, {blob.Blob.Length} bytes]");
                            break;
                    }
                }

                return new McpResourceReadResult(false, string.Join(Environment.NewLine, parts));
            }
            catch (Exception exception)
            {
                return new McpResourceReadResult(true, exception.Message);
            }
        }

        public async Task<IReadOnlyList<McpPromptDescriptor>> ListPromptsAsync(CancellationToken cancellationToken)
        {
            try
            {
                var prompts = await client.ListPromptsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                return prompts
                    .Select(prompt => new McpPromptDescriptor(
                        prompt.Name,
                        prompt.Description ?? "",
                        (prompt.ProtocolPrompt?.Arguments ?? [])
                            .Select(argument => new McpPromptArgument(argument.Name, argument.Description ?? "", argument.Required is true))
                            .ToArray()))
                    .ToArray();
            }
            catch (Exception)
            {
                // The server does not implement prompts, or the call failed; an empty list is the honest answer.
                return [];
            }
        }

        public async Task<McpPromptResult> GetPromptAsync(string promptName, string argumentsJson, CancellationToken cancellationToken)
        {
            try
            {
                var result = await client.GetPromptAsync(promptName, ParseArguments(argumentsJson), cancellationToken: cancellationToken).ConfigureAwait(false);
                var text = string.Join(Environment.NewLine,
                    (result.Messages ?? []).Select(message => $"{message.Role}: {DescribeContent(message.Content)}"));
                return new McpPromptResult(false, text);
            }
            catch (Exception exception)
            {
                return new McpPromptResult(true, exception.Message);
            }
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();

        private static string DescribeContent(ContentBlock? content) => content switch
        {
            TextContentBlock text => text.Text ?? "",
            ImageContentBlock => "[image]",
            null => "",
            _ => content.GetType().Name
        };

        private static IReadOnlyDictionary<string, object?> ParseArguments(string argumentsJson)
        {
            if (string.IsNullOrWhiteSpace(argumentsJson)) return new Dictionary<string, object?>();
            using var document = JsonDocument.Parse(argumentsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("MCP tool arguments must be a JSON object.");
            return document.RootElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value.Clone(), StringComparer.Ordinal);
        }
    }
}
