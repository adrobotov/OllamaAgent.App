using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>
/// Reads the latest release from the GitHub Releases API.
/// </summary>
/// <remarks>
/// Every failure mode of a network call is turned into <c>null</c>: a proxy that answers 403, an empty
/// body, a rate-limited API or a machine with no route out all mean the same thing to the user, which is
/// that nothing can be offered. Only the caller's own cancellation is propagated.
/// </remarks>
public sealed class UpdateChecker : IUpdateChecker
{
    internal const string ReleasesApiUrl = "https://api.github.com/repos/adrobotov/OllamaAgent.App/releases/latest";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly IHttpClientProvider _httpClientProvider;
    private readonly Uri _releasesApiUri;
    private readonly IAppLogger _logger;

    public UpdateChecker(
        IHttpClientProvider httpClientProvider,
        string releasesApiUrl = ReleasesApiUrl,
        IAppLogger? logger = null)
    {
        _httpClientProvider = httpClientProvider;
        _releasesApiUri = new Uri(releasesApiUrl);
        _logger = logger ?? NullAppLogger.Instance;
    }

    public async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = _httpClientProvider.CreateClient(timeout: RequestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, _releasesApiUri);

            // The API requires a User-Agent and answers 403 to the default .NET one.
            request.Headers.UserAgent.ParseAdd($"OllamaAgent/{ProductInfo.Version}");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.Warning($"Update check returned {(int)response.StatusCode}", "update");
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Parse(body, current);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            // TaskCanceledException without a cancellation request is the HttpClient timeout.
            _logger.Warning($"Update check failed: {ex.Message}", "update");
            return null;
        }
    }

    private static UpdateInfo? Parse(string body, Version current)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return null;

        if (!TryGetVersion(root, out var published) || published <= current)
            return null;

        var download = ReadString(root, "html_url") ?? ReadFirstAssetUrl(root);
        return download is not null && Uri.TryCreate(download, UriKind.Absolute, out var uri)
            ? new UpdateInfo(published, uri)
            : null;
    }

    private static bool TryGetVersion(JsonElement root, out Version version)
    {
        var tag = ReadString(root, "tag_name");
        if (tag is null)
        {
            version = new Version(0, 0, 0);
            return false;
        }

        var text = tag.Trim();
        if (text is not { Length: 0 } && (text[0] is 'v' or 'V'))
            text = text[1..];

        // System.Version cannot carry a prerelease suffix, so "0.8.0-rc.1" is compared as 0.8.0.
        var suffix = text.IndexOfAny(['-', '+']);
        if (suffix >= 0)
            text = text[..suffix];

        if (!Version.TryParse(text, out var parsed))
        {
            version = new Version(0, 0, 0);
            return false;
        }

        version = parsed;
        return true;
    }

    private static string? ReadFirstAssetUrl(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object)
            {
                var url = ReadString(asset, "browser_download_url");
                if (url is not null)
                    return url;
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;
}
