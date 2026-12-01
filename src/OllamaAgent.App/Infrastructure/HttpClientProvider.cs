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
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All
        };
        var client = new HttpClient(handler);
        if (baseAddress is not null) client.BaseAddress = baseAddress;
        if (timeout is not null) client.Timeout = timeout.Value;
        return client;
    }
}
