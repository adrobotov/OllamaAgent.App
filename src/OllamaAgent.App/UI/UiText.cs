using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;

namespace OllamaAgent.App.UI;

/// <summary>
/// Resolves localized strings from the merged language resources. Falls back to the supplied default when
/// the resource is missing or no application host is running (unit tests), so view models stay testable
/// without an Avalonia application. Values are cached because the language is fixed for the process.
/// </summary>
public static class UiText
{
    private static readonly ConcurrentDictionary<string, string?> Cache = new();

    /// <summary>Returns the localized string for <paramref name="key"/>, or <paramref name="fallback"/>.</summary>
    public static string Get(string key, string fallback)
    {
        var value = Cache.GetOrAdd(key, Resolve);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    /// <summary>Returns the localized string formatted with the supplied arguments.</summary>
    public static string Format(string key, string fallback, params object?[] args)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, Get(key, fallback), args);

    private static string? Resolve(string key)
    {
        try
        {
            var app = Application.Current;
            if (app is null) return null;
            return app.TryGetResource(key, app.ActualThemeVariant, out var value) ? value as string : null;
        }
        catch
        {
            return null;
        }
    }
}