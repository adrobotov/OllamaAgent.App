namespace OllamaAgent.App;

/// <summary>
/// Single source of truth for the Ollama server address: how a user-typed value is validated and
/// normalized before it is stored, and how the stored value is shown in the UI.
/// </summary>
/// <remarks>
/// The settings dialog and <see cref="AgentSettings.Validate"/> both go through <see cref="TryNormalize"/>,
/// so the address a user types is exactly the address the HTTP client is later built from. Rejection
/// reasons are user-facing on purpose: silently falling back to the default address is what made a
/// mistyped or scheme-less value look like "the app ignores my settings and uses localhost".
/// </remarks>
public static class OllamaAddress
{
    /// <summary>Address used when nothing was configured, and the fallback when a value cannot be used.</summary>
    public const string Default = "http://localhost:11434/";

    /// <summary>
    /// Normalizes <paramref name="value"/> into the absolute base address that is stored in settings and
    /// handed to <see cref="HttpClient.BaseAddress"/>: always absolute, always http or https, always with a
    /// trailing slash so relative request paths such as <c>api/chat</c> resolve against it.
    /// </summary>
    /// <returns>false plus the reason, when the value cannot address an Ollama server.</returns>
    public static bool TryNormalize(string? value, out string normalized, out string? error)
    {
        normalized = Default;
        error = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Укажите адрес Ollama-сервера, например http://localhost:11434.";
            return false;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
        {
            error = $"Не удалось разобрать адрес «{value}». Ожидается вид http://хост:порт.";
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            error = $"Адрес «{value}» использует scheme «{uri.Scheme}», поддерживаются только http и https.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "Адрес не должен содержать строку запроса или якорь.";
            return false;
        }

        normalized = uri.AbsoluteUri.TrimEnd('/') + "/";
        return true;
    }

    /// <summary>Host and port for the connection panel, e.g. <c>localhost:11434</c>.</summary>
    public static string DisplayName(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return endpoint?.Trim() ?? Default;
        return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
    }
}
