using System.Net;

namespace OllamaAgent.App;

public interface IHttpClientProvider
{
    HttpClient CreateClient(Uri? baseAddress = null, TimeSpan? timeout = null);
}

public sealed class HttpClientProvider : IHttpClientProvider
{
    public HttpClient CreateClient(Uri? baseAddress = null, TimeSpan? timeout = null)
    {
        var client = new HttpClient(CreateHandler());
        if (baseAddress is not null) client.BaseAddress = baseAddress;
        if (timeout is not null) client.Timeout = timeout.Value;
        return client;
    }

    /// <summary>
    /// Builds the transport handler with a bounded connect timeout. Response-header and body-read
    /// limits are enforced per request by <see cref="OllamaClient"/> (<see cref="IdleTimeoutStream"/>),
    /// because <see cref="SocketsHttpHandler"/> exposes no such properties and the overall
    /// <see cref="HttpClient.Timeout"/> cannot cover token streaming.
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = Constants.HttpConnectTimeout
    };
}
