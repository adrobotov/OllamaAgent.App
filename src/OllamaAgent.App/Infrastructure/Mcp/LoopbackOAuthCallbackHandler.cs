using System.Diagnostics;
using System.Net;
using ModelContextProtocol.Authentication;

namespace OllamaAgent.App;

/// <summary>
/// Completes an OAuth 2.1 authorization on a loopback address: it opens the browser, waits for the redirect
/// and hands the code back to the SDK.
/// </summary>
/// <remarks>
/// The SDK owns the authorization request: it chooses the redirect URI, generates <c>state</c> and exchanges
/// the code. This class only serves the redirect. The browser is opened through an injected delegate so a test
/// can drive the flow without a desktop session, and the listener accepts a single request on the port of the
/// redirect URI, then closes. The flow is bounded by <see cref="DefaultTimeout"/>; a user who never finishes
/// the login gets an exception instead of a connection stuck in <c>Connecting</c>.
/// </remarks>
public sealed class LoopbackOAuthCallbackHandler
{
    /// <summary>How long the user has to finish the login before the connection attempt fails.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    private readonly Func<Uri, CancellationToken, Task> _openBrowser;
    private readonly IAppLogger _logger;
    private readonly TimeSpan _timeout;

    /// <param name="openBrowser">Opens the authorization page; defaults to the system browser.</param>
    /// <param name="logger">Receives the diagnostic messages; secrets are never logged.</param>
    /// <param name="timeout">How long to wait for the redirect; null uses <see cref="DefaultTimeout"/>.</param>
    public LoopbackOAuthCallbackHandler(Func<Uri, CancellationToken, Task>? openBrowser = null, IAppLogger? logger = null, TimeSpan? timeout = null)
    {
        _openBrowser = openBrowser ?? OpenSystemBrowser;
        _logger = logger ?? NullAppLogger.Instance;
        _timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>Runs one authorization: starts the listener, opens the browser and returns the response.</summary>
    public async Task<AuthorizationResult?> HandleAsync(AuthorizationCallbackContext context, CancellationToken cancellationToken)
    {
        var redirect = context.RedirectUri;
        if (!redirect.IsLoopback || redirect.Port <= 0)
            throw new InvalidOperationException($"OAuth redirect uri must be a loopback address with a port: {redirect}");

        var prefix = $"{redirect.Scheme}://{redirect.Host}:{redirect.Port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        _logger.Info($"OAuth redirect listener started on {prefix}", "mcp");

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            await _openBrowser(context.AuthorizationUri, cancellationToken).ConfigureAwait(false);

            var request = await listener.GetContextAsync().WaitAsync(timeout.Token).ConfigureAwait(false);
            var result = ReadResponse(request.Request);
            await WriteResponseAsync(request.Response).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"OAuth authorization did not complete within {_timeout.TotalSeconds:0} s.");
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Reads the authorization response out of the redirect query string.</summary>
    private static AuthorizationResult ReadResponse(HttpListenerRequest request)
    {
        var query = request.QueryString;
        var error = query["error"];
        if (!string.IsNullOrEmpty(error))
        {
            var description = query["error_description"];
            throw new InvalidOperationException(string.IsNullOrEmpty(description)
                ? $"OAuth authorization failed: {error}"
                : $"OAuth authorization failed: {error} ({description})");
        }

        var code = query["code"];
        if (string.IsNullOrEmpty(code))
            throw new InvalidOperationException("OAuth redirect did not carry an authorization code.");

        return new AuthorizationResult
        {
            Code = code,
            State = query["state"],
            Iss = query["iss"]
        };
    }

    private static async Task WriteResponseAsync(HttpListenerResponse response)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(
            "<!doctype html><html><body><p>Authorization complete. You can close this tab.</p></body></html>");
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body).ConfigureAwait(false);
        response.Close();
    }

    private static Task OpenSystemBrowser(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    }
}
