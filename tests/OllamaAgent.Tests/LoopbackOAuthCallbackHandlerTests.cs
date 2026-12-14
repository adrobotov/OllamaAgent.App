using System.Net;
using System.Net.Sockets;
using ModelContextProtocol.Authentication;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The loopback handler is the only part of the OAuth flow that runs on the user's machine, so it is tested
/// against a real socket: a redirect request with a code must come back as an authorization result.
/// </summary>
public sealed class LoopbackOAuthCallbackHandlerTests
{
    [Fact]
    public async Task HandleAsync_ReturnsTheCodeStateAndIssuerFromTheRedirect()
    {
        var redirect = LoopbackRedirect();
        var handler = new LoopbackOAuthCallbackHandler(
            (_, _) => SendRedirect(redirect, "?code=abc&state=xyz&iss=https%3A%2F%2Fauth.example"),
            timeout: TimeSpan.FromSeconds(5));

        var result = await handler.HandleAsync(Context(redirect), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("abc", result.Code);
        Assert.Equal("xyz", result.State);
        Assert.Equal("https://auth.example", result.Iss);
    }

    [Fact]
    public async Task HandleAsync_RejectsANonLoopbackRedirect()
    {
        var handler = new LoopbackOAuthCallbackHandler((_, _) => Task.CompletedTask);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(Context(new Uri("https://example.com/callback")), CancellationToken.None));

        Assert.Contains("loopback", error.Message);
    }

    [Fact]
    public async Task HandleAsync_TimesOutWhenTheBrowserNeverRedirects()
    {
        var redirect = LoopbackRedirect();
        var handler = new LoopbackOAuthCallbackHandler((_, _) => Task.CompletedTask, timeout: TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAsync<TimeoutException>(() => handler.HandleAsync(Context(redirect), CancellationToken.None));
    }

    [Fact]
    public async Task HandleAsync_ReportsAnAuthorizationError()
    {
        var redirect = LoopbackRedirect();
        var handler = new LoopbackOAuthCallbackHandler(
            (_, _) => SendRedirect(redirect, "?error=access_denied&error_description=user%20refused"),
            timeout: TimeSpan.FromSeconds(5));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(Context(redirect), CancellationToken.None));

        Assert.Contains("access_denied", error.Message);
        Assert.Contains("user refused", error.Message);
    }

    private static AuthorizationCallbackContext Context(Uri redirect) => new()
    {
        AuthorizationUri = new Uri("https://auth.example/authorize?client_id=test"),
        RedirectUri = redirect
    };

    /// <summary>Finds a free loopback port, then builds the redirect uri the SDK would have chosen.</summary>
    private static Uri LoopbackRedirect()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new Uri($"http://127.0.0.1:{port}/callback");
    }

    /// <summary>
    /// Plays the browser. The redirect is sent in the background so the handler can start accepting it;
    /// the test waits on the handler's result, not on this request.
    /// </summary>
    private static Task SendRedirect(Uri redirect, string query)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var http = new HttpClient();
                using var response = await http.GetAsync(redirect + query);
            }
            catch (HttpRequestException) { }
        });
        return Task.CompletedTask;
    }
}
