using ModelContextProtocol.Client;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The transport options are what keeps a launched server from inheriting the user's whole environment and
/// what decides how a remote endpoint is probed. They are built here without starting anything, so the
/// security-relevant choices are checked in the offline test run.
/// </summary>
public sealed class McpRemoteTransportTests
{
    [Fact]
    public void BuildStdioOptions_DoesNotInheritTheParentEnvironment()
    {
        var options = SdkMcpClientFactory.BuildStdioOptions(new McpServerConfig("srv", Command: "node"));

        Assert.False(options.InheritEnvironmentVariables);
        Assert.Equal("node", options.Command);
        Assert.Equal("srv", options.Name);
        Assert.Equal(TimeSpan.FromSeconds(5), options.ShutdownTimeout);
    }

    [Fact]
    public void BuildStdioOptions_ForwardsOnlyTheCuratedDefaultsPlusTheConfiguredVariables()
    {
        var options = SdkMcpClientFactory.BuildStdioOptions(
            new McpServerConfig("srv", Command: "node", Env: new Dictionary<string, string> { ["TOKEN"] = "${MCP_TOKEN}", ["HOME"] = "overridden" }),
            lookup: name => name == "MCP_TOKEN" ? "secret" : null);

        Assert.NotNull(options.EnvironmentVariables);
        Assert.Equal("secret", options.EnvironmentVariables!["TOKEN"]);
        Assert.Equal("overridden", options.EnvironmentVariables["HOME"]);
        Assert.False(options.EnvironmentVariables.ContainsKey("PATH") && options.EnvironmentVariables["PATH"] is null);
    }

    [Fact]
    public void BuildStdioOptions_KeepsTheArgumentsInOrder()
    {
        var options = SdkMcpClientFactory.BuildStdioOptions(new McpServerConfig("srv", Command: "npx", Args: ["-y", "server"]));

        Assert.Equal(["-y", "server"], options.Arguments);
    }

    [Fact]
    public void BuildHttpOptions_ProbesTheTransportWhenTheConfigurationDoesNotNameOne()
    {
        var options = SdkMcpClientFactory.BuildHttpOptions(new McpServerConfig("srv", Url: "https://example.test/mcp"));

        Assert.Equal(HttpTransportMode.AutoDetect, options.TransportMode);
        Assert.Equal(new Uri("https://example.test/mcp"), options.Endpoint);
        Assert.Null(options.AdditionalHeaders);
    }

    [Fact]
    public void BuildHttpOptions_UsesTheTransportTheConfigurationNames()
    {
        var sse = SdkMcpClientFactory.BuildHttpOptions(new McpServerConfig("srv", Url: "https://example.test/sse", Transport: McpTransportKind.Sse));
        var http = SdkMcpClientFactory.BuildHttpOptions(new McpServerConfig("srv", Url: "https://example.test/mcp", Transport: McpTransportKind.StreamableHttp));

        Assert.Equal(HttpTransportMode.Sse, sse.TransportMode);
        Assert.Equal(HttpTransportMode.StreamableHttp, http.TransportMode);
    }

    [Fact]
    public void BuildHttpOptions_ExpandsHeaderPlaceholdersAndAppliesTheTimeout()
    {
        var options = SdkMcpClientFactory.BuildHttpOptions(
            new McpServerConfig("srv", Url: "https://${HOST}/mcp",
                Headers: new Dictionary<string, string> { ["Authorization"] = "Bearer ${MCP_TOKEN}" },
                TimeoutSeconds: 45),
            lookup: name => name switch { "HOST" => "example.test", "MCP_TOKEN" => "secret", _ => null });

        Assert.Equal(new Uri("https://example.test/mcp"), options.Endpoint);
        Assert.Equal("Bearer secret", options.AdditionalHeaders!["Authorization"]);
        Assert.Equal(TimeSpan.FromSeconds(45), options.ConnectionTimeout);
    }

    [Fact]
    public void BuildHttpOptions_NeverLetsTheTimeoutFallBelowTheFloor()
    {
        var options = SdkMcpClientFactory.BuildHttpOptions(new McpServerConfig("srv", Url: "https://example.test/mcp", TimeoutSeconds: 1));

        Assert.Equal(TimeSpan.FromSeconds(5), options.ConnectionTimeout);
    }

    [Fact]
    public void AStdioServerIsNotTreatedAsRemoteAndAViceVersa()
    {
        Assert.False(new McpServerConfig("srv", Command: "node").IsRemote);
        Assert.True(new McpServerConfig("srv", Url: "https://example.test/mcp").IsRemote);
        Assert.True(new McpServerConfig("srv", Url: "https://example.test/sse", Transport: McpTransportKind.Sse).IsRemote);
    }

    [Fact]
    public void BuildHttpOptions_LeavesOAuthOffWhenTheServerHasNoOAuthBlock()
        => Assert.Null(SdkMcpClientFactory.BuildHttpOptions(new McpServerConfig("srv", Url: "https://example.test/mcp")).OAuth);

    [Fact]
    public void BuildHttpOptions_MapsTheOAuthBlockAndExpandsSecrets()
    {
        var server = new McpServerConfig("srv", Url: "https://example.test/mcp",
            OAuth: new McpOAuthConfig("client-id", "${MCP_SECRET}", ["read"], "http://127.0.0.1:7777/callback"));

        var oauth = SdkMcpClientFactory.BuildHttpOptions(server, name => name == "MCP_SECRET" ? "resolved" : null).OAuth;

        Assert.NotNull(oauth);
        Assert.Equal("client-id", oauth.ClientId);
        Assert.Equal("resolved", oauth.ClientSecret);
        Assert.Equal(["read"], oauth.Scopes);
        Assert.Equal(new Uri("http://127.0.0.1:7777/callback"), oauth.RedirectUri);
    }

    [Fact]
    public void BuildHttpOptions_UsesAFreeLoopbackRedirectWhenTheConfigurationNamesNone()
    {
        var oauth = SdkMcpClientFactory.BuildHttpOptions(
            new McpServerConfig("srv", Url: "https://example.test/mcp", OAuth: new McpOAuthConfig())).OAuth;

        Assert.NotNull(oauth);
        Assert.True(oauth.RedirectUri.IsLoopback);
        Assert.True(oauth.RedirectUri.Port > 0);
    }
}
