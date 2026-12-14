using System.Net;
using System.Net.Sockets;
using ModelContextProtocol.Authentication;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// Tests that bind loopback ports run in one collection: xUnit parallelises test classes by default, and two
/// classes probing the same ephemeral port can hand the same number to both listeners.
/// </summary>
[CollectionDefinition("LoopbackPorts")]
public sealed class LoopbackPortsCollection
{
}

/// <summary>
/// The loopback handler is the only part of the OAuth flow that runs on the user's machine, so it is tested
/// against a real socket: a redirect request with a code must come back as an authorization result.
/// </summary>
[Collection("LoopbackPorts")]
public sealed class LoopbackOAuthCallbackHandlerTests
{
    [Fact]
    public async Task HandleAsync_ReturnsTheCodeStateAndIssuerFromTheRedirect()
    {
        var result = await WithFreeRedirectAsync(async redirect =>
        {
            var handler = new LoopbackOAuthCallbackHandler(
                (_, _) => SendRedirect(redirect, "?code=abc&state=xyz&iss=https%3A%2F%2Fauth.example"),
                timeout: TimeSpan.FromSeconds(5));
            return await handler.HandleAsync(Context(redirect), CancellationToken.None);
        });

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
        await Assert.ThrowsAsync<TimeoutException>(() => WithFreeRedirectAsync(async redirect =>
        {
            var handler = new LoopbackOAuthCallbackHandler((_, _) => Task.CompletedTask, timeout: TimeSpan.FromMilliseconds(200));
            return await handler.HandleAsync(Context(redirect), CancellationToken.None);
        }));
    }

    [Fact]
    public async Task HandleAsync_ReportsAnAuthorizationError()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => WithFreeRedirectAsync(async redirect =>
        {
            var handler = new LoopbackOAuthCallbackHandler(
                (_, _) => SendRedirect(redirect, "?error=access_denied&error_description=user%20refused"),
                timeout: TimeSpan.FromSeconds(5));
            return await handler.HandleAsync(Context(redirect), CancellationToken.None);
        }));

        Assert.Contains("access_denied", error.Message);
        Assert.Contains("user refused", error.Message);
    }

    /// <summary>
    /// Picks a free loopback port, runs the body and retries on a port collision: the port is released before
    /// the handler binds it, so another listener can take it in between. The retry matters on CI runners, where
    /// the ephemeral port range is narrow and several suites probe ports at once.
    /// </summary>
    private static async Task<T> WithFreeRedirectAsync<T>(Func<Uri, Task<T>> body, int attempts = 3)
    {
        for (var attempt = 1; ; attempt++)
        {
            var redirect = LoopbackRedirect();
            try
            {
                return await body(redirect);
            }
            catch (HttpListenerException) when (attempt < attempts)
            {
                // The port was taken between the probe and the bind; pick another one.
            }
        }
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
