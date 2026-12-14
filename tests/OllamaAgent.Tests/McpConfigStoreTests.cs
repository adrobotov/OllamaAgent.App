using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The MCP configuration is read from a file other MCP hosts write, so the tests pin the portable field
/// names, the merge order and the placeholder expansion rather than the C# record shape.
/// </summary>
public sealed class McpConfigStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ollama-mcp-" + Guid.NewGuid().ToString("N"));

    public McpConfigStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string Write(string name, string json)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public async Task LoadAsync_ReadsThePortableMcpServersShape()
    {
        var path = Write("mcp.json", """
            {
              "mcpServers": {
                "local": {
                  "command": "npx",
                  "args": ["-y", "@modelcontextprotocol/server-everything"],
                  "env": { "TOKEN": "${MCP_TOKEN}" },
                  "cwd": "C:\\work"
                },
                "remote": {
                  "type": "streamable-http",
                  "url": "https://example.test/mcp",
                  "headers": { "Authorization": "Bearer ${MCP_TOKEN}" },
                  "disabled": true,
                  "timeout": 90
                }
              }
            }
            """);

        var servers = await McpConfigStore.LoadAsync(path);

        Assert.Equal(2, servers.Count);
        var local = Assert.Single(servers, server => server.Name == "local");
        Assert.Equal(McpTransportKind.Stdio, local.ResolvedTransport);
        Assert.Equal("npx", local.Command);
        Assert.Equal(["-y", "@modelcontextprotocol/server-everything"], local.Args);
        Assert.Equal("C:\\work", local.WorkingDirectory);
        Assert.True(local.Enabled);

        var remote = Assert.Single(servers, server => server.Name == "remote");
        Assert.Equal(McpTransportKind.StreamableHttp, remote.ResolvedTransport);
        Assert.True(remote.IsRemote);
        Assert.False(remote.Enabled);
        Assert.Equal(90, remote.TimeoutSeconds);
        Assert.Equal("https://example.test/mcp", remote.Url);
    }

    [Fact]
    public async Task LoadAsync_InfersTheTransportFromTheFieldsWhenTypeIsMissing()
    {
        var path = Write("mcp.json", """
            {"mcpServers": {"byUrl": {"url": "https://example.test/mcp"}, "byCommand": {"command": "node"}}}
            """);

        var servers = await McpConfigStore.LoadAsync(path);

        Assert.Equal(McpTransportKind.StreamableHttp, Assert.Single(servers, server => server.Name == "byUrl").ResolvedTransport);
        Assert.Equal(McpTransportKind.Stdio, Assert.Single(servers, server => server.Name == "byCommand").ResolvedTransport);
    }

    [Fact]
    public async Task LoadAsync_AcceptsSseAndTheWildcardToolList()
    {
        var path = Write("mcp.json", """
            {"mcpServers": {"remote": {"type": "sse", "url": "https://example.test/sse", "tools": ["*"]}}}
            """);

        var server = Assert.Single(await McpConfigStore.LoadAsync(path));

        Assert.Equal(McpTransportKind.Sse, server.ResolvedTransport);
        Assert.Null(server.ToolFilter);
        Assert.True(server.IsToolAllowed("anything"));
    }

    [Fact]
    public async Task LoadAsync_LetsTheProjectFileOverrideTheGlobalEntryByName()
    {
        var global = Write("global.json", """
            {"mcpServers": {"shared": {"command": "global-cmd"}, "globalOnly": {"command": "g"}}}
            """);
        var project = Write("project.json", """
            {"mcpServers": {"shared": {"command": "project-cmd"}}}
            """);

        var servers = await McpConfigStore.LoadAsync(global, project);

        Assert.Equal("project-cmd", Assert.Single(servers, server => server.Name == "shared").Command);
        Assert.Contains(servers, server => server.Name == "globalOnly");
    }

    [Fact]
    public async Task LoadAsync_QuarantinesACorruptFileInsteadOfFailing()
    {
        var path = Write("mcp.json", "{ this is not json");

        var servers = await McpConfigStore.LoadAsync(path);

        Assert.Empty(servers);
        Assert.False(File.Exists(path));
        Assert.NotEmpty(Directory.GetFiles(_root, "*.corrupt-*"));
    }

    [Fact]
    public async Task LoadAsync_ReturnsEmptyWhenTheFileIsMissing()
        => Assert.Empty(await McpConfigStore.LoadAsync(Path.Combine(_root, "missing.json")));

    [Fact]
    public async Task LoadAsync_DropsEntriesThatCannotBeConnectedTo()
    {
        var path = Write("mcp.json", """
            {"mcpServers": {"noCommand": {"args": ["x"]}, "noUrl": {"type": "http"}, "good": {"command": "node"}}}
            """);

        var server = Assert.Single(await McpConfigStore.LoadAsync(path));

        Assert.Equal("good", server.Name);
    }

    [Fact]
    public async Task SaveAsync_RoundTripsThePortableShape()
    {
        var path = Path.Combine(_root, "out.json");
        var servers = new[]
        {
            new McpServerConfig("local", Command: "npx", Args: ["-y", "server"], Env: new Dictionary<string, string> { ["K"] = "${V}" }, WorkingDirectory: _root),
            new McpServerConfig("remote", Url: "https://example.test/mcp", Transport: McpTransportKind.StreamableHttp,
                Headers: new Dictionary<string, string> { ["Authorization"] = "Bearer ${V}" }, Enabled: false,
                EnabledTools: ["a", "b"], TimeoutSeconds: 30)
        };

        await McpConfigStore.SaveAsync(path, servers);
        var loaded = await McpConfigStore.LoadAsync(path);

        var local = Assert.Single(loaded, server => server.Name == "local");
        Assert.Equal("npx", local.Command);
        Assert.Equal(["-y", "server"], local.Args);
        Assert.Equal("${V}", local.Env["K"]);
        Assert.Equal(_root, local.WorkingDirectory);

        var remote = Assert.Single(loaded, server => server.Name == "remote");
        Assert.Equal(McpTransportKind.StreamableHttp, remote.ResolvedTransport);
        Assert.False(remote.Enabled);
        Assert.Equal(["a", "b"], remote.EnabledTools);
        Assert.Equal(30, remote.TimeoutSeconds);
        Assert.Equal("Bearer ${V}", remote.Headers["Authorization"]);
    }

    [Fact]
    public async Task SaveAsync_WritesThemcpServersKeyOtherHostsExpect()
    {
        var path = Path.Combine(_root, "out.json");

        await McpConfigStore.SaveAsync(path, [new McpServerConfig("local", Command: "node")]);

        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("\"mcpServers\"", json);
        Assert.Contains("\"command\": \"node\"", json);
        Assert.Contains("\"type\": \"stdio\"", json);
    }

    [Fact]
    public async Task SaveAsync_SkipsInvalidEntries()
    {
        var path = Path.Combine(_root, "out.json");

        await McpConfigStore.SaveAsync(path, [new McpServerConfig("broken", Args: ["x"]), new McpServerConfig("ok", Command: "node")]);

        Assert.Equal("ok", Assert.Single(await McpConfigStore.LoadAsync(path)).Name);
    }

    [Theory]
    [InlineData("${TOKEN}", "secret", "secret")]
    [InlineData("Bearer ${TOKEN}", "secret", "Bearer secret")]
    [InlineData("${TOKEN:-fallback}", null, "fallback")]
    [InlineData("${TOKEN:-fallback}", "set", "set")]
    [InlineData("${MISSING}", null, "")]
    [InlineData("plain", null, "plain")]
    [InlineData("${A}-${B}", null, "-")]
    public void Expand_ResolvesEnvironmentPlaceholders(string value, string? environment, string expected)
        => Assert.Equal(expected, McpServerConfig.Expand(value, _ => environment));

    [Fact]
    public void ResolveEnvAndHeadersUseTheirOwnDictionaries()
    {
        var server = new McpServerConfig("srv", Command: "node",
            Env: new Dictionary<string, string> { ["E"] = "${E_VAR}" },
            Headers: new Dictionary<string, string> { ["H"] = "${H_VAR}" });

        var env = server.ResolveEnv(name => name == "E_VAR" ? "env-value" : null);
        var headers = server.ResolveHeaders(name => name == "H_VAR" ? "header-value" : null);

        Assert.Equal("env-value", env["E"]);
        Assert.Equal("header-value", headers["H"]);
    }

    [Fact]
    public void ResolveUrlExpandsPlaceholders()
    {
        var server = new McpServerConfig("srv", Url: "https://${HOST}/mcp");

        Assert.Equal("https://example.test/mcp", server.ResolveUrl(name => name == "HOST" ? "example.test" : null));
    }

    [Theory]
    [InlineData("stdio", "node", null, McpTransportKind.Stdio)]
    [InlineData("http", null, "https://a.test/mcp", McpTransportKind.StreamableHttp)]
    [InlineData("streamable-http", null, "https://a.test/mcp", McpTransportKind.StreamableHttp)]
    [InlineData("sse", null, "https://a.test/sse", McpTransportKind.Sse)]
    public void Validate_AcceptsEachSupportedTransport(string type, string? command, string? url, McpTransportKind expected)
    {
        var server = new McpServerConfig("srv", Command: command, Url: url,
            Transport: type switch
            {
                "stdio" => McpTransportKind.Stdio,
                "sse" => McpTransportKind.Sse,
                _ => McpTransportKind.StreamableHttp
            });

        Assert.Null(McpServerConfig.Validate(server));
        Assert.Equal(expected, server.ResolvedTransport);
    }

    [Theory]
    [InlineData("", "node", null)]
    [InlineData("with space", "node", null)]
    [InlineData("srv", null, null)]
    [InlineData("srv", "node", "not-a-url")]
    [InlineData("srv", null, "ftp://example.test/mcp")]
    public void Validate_RejectsConfigurationsThatCannotConnect(string name, string? command, string? url)
    {
        var server = new McpServerConfig(name, Command: command, Url: url,
            Transport: url is null ? McpTransportKind.Stdio : McpTransportKind.StreamableHttp);

        Assert.NotNull(McpServerConfig.Validate(server));
    }

    [Fact]
    public void IsToolAllowed_HonoursBothAllowAndDenyLists()
    {
        var allowList = new McpServerConfig("srv", Command: "node", EnabledTools: ["GetIssue"]);
        Assert.True(allowList.IsToolAllowed("getissue"));
        Assert.False(allowList.IsToolAllowed("DeleteIssue"));

        var denyList = new McpServerConfig("srv", Command: "node", DisabledTools: ["DeleteIssue"]);
        Assert.True(denyList.IsToolAllowed("GetIssue"));
        Assert.False(denyList.IsToolAllowed("deleteissue"));
    }

    [Fact]
    public async Task LoadAsync_ReadsTheOAuthBlock()
    {
        var path = Write("mcp.json", """
            {
              "mcpServers": {
                "remote": {
                  "type": "streamable-http",
                  "url": "https://example.test/mcp",
                  "oauth": {
                    "clientId": "client-id",
                    "clientSecret": "${MCP_SECRET}",
                    "scopes": ["read", "write"],
                    "redirectUri": "http://127.0.0.1:7777/callback"
                  }
                }
              }
            }
            """);

        var server = Assert.Single(await McpConfigStore.LoadAsync(path));

        Assert.NotNull(server.OAuth);
        Assert.Equal("client-id", server.OAuth.ClientId);
        Assert.Equal("${MCP_SECRET}", server.OAuth.ClientSecret);
        Assert.Equal(["read", "write"], server.OAuth.Scopes);
        Assert.Equal("http://127.0.0.1:7777/callback", server.OAuth.RedirectUri);
    }

    [Fact]
    public async Task SaveAsync_RoundTripsTheOAuthBlock()
    {
        var path = Path.Combine(_root, "out.json");
        var servers = new[]
        {
            new McpServerConfig("remote", Url: "https://example.test/mcp",
                OAuth: new McpOAuthConfig("client-id", "${MCP_SECRET}", ["read"], "http://127.0.0.1:7777/callback"))
        };

        await McpConfigStore.SaveAsync(path, servers);
        var loaded = Assert.Single(await McpConfigStore.LoadAsync(path));

        Assert.NotNull(loaded.OAuth);
        Assert.Equal("client-id", loaded.OAuth.ClientId);
        Assert.Equal("${MCP_SECRET}", loaded.OAuth.ClientSecret);
        Assert.Equal(["read"], loaded.OAuth.Scopes);
    }

    [Fact]
    public void Validate_RejectsOAuthOnAStdioServer()
        => Assert.Contains("not a remote server", McpServerConfig.Validate(
            new McpServerConfig("srv", Command: "node", OAuth: new McpOAuthConfig())));

    [Fact]
    public void Validate_RejectsAnEmptyOAuthScope()
        => Assert.Contains("empty OAuth scope", McpServerConfig.Validate(
            new McpServerConfig("srv", Url: "https://example.test/mcp", OAuth: new McpOAuthConfig(Scopes: ["", "read"]))));

    [Fact]
    public void ResolveOAuth_ExpandsPlaceholdersInTheWholeBlock()
    {
        var server = new McpServerConfig("srv", Url: "https://example.test/mcp",
            OAuth: new McpOAuthConfig("${CLIENT}", "${SECRET}", ["${SCOPE}"], "${REDIRECT}"));

        var oauth = server.ResolveOAuth(name => name switch
        {
            "CLIENT" => "resolved-client",
            "SECRET" => "resolved-secret",
            "SCOPE" => "read",
            "REDIRECT" => "http://127.0.0.1:9999/callback",
            _ => null
        }).OAuth;

        Assert.NotNull(oauth);
        Assert.Equal("resolved-client", oauth.ClientId);
        Assert.Equal("resolved-secret", oauth.ClientSecret);
        Assert.Equal(["read"], oauth.Scopes);
        Assert.Equal("http://127.0.0.1:9999/callback", oauth.RedirectUri);
    }
}
