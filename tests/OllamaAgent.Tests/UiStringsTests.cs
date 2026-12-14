using System.Xml.Linq;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The two language files are the only place the main window gets its words from, so the test checks the
/// two invariants that a missing translation would break: the same key set in both files, and every key
/// actually referenced by the window.
/// </summary>
public sealed class UiStringsTests
{
    private static readonly XNamespace XNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EveryStringInTheRussianDictionaryExistsInEnglish()
    {
        var russian = LoadKeys("Strings.ru.axaml");
        var english = LoadKeys("Strings.en.axaml");

        Assert.NotEmpty(russian);
        Assert.Equal(russian.OrderBy(key => key, StringComparer.Ordinal), english.OrderBy(key => key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Strings.ru.axaml")]
    [InlineData("Strings.en.axaml")]
    public void EveryStringHasText(string file)
    {
        foreach (var (key, value) in LoadValues(file))
            Assert.False(string.IsNullOrWhiteSpace(value), $"Strings.{key} is empty in {file}.");
    }

    [Fact]
    public void EveryKeyIsUsedByAWindow()
    {
        var windows = string.Join('\n',
            File.ReadAllText(FindRepositoryFile("src/OllamaAgent.App/UI/MainWindow.axaml")!),
            File.ReadAllText(FindRepositoryFile("src/OllamaAgent.App/UI/SettingsWindow.axaml")!));

        foreach (var key in LoadKeys("Strings.ru.axaml"))
            Assert.Contains(key, windows);
    }

    [Fact]
    public void TheMainWindowKeepsNoUntranslatedLabels()
    {
        var window = File.ReadAllText(FindRepositoryFile("src/OllamaAgent.App/UI/MainWindow.axaml")!);

        // Only the glyph buttons are left as literals: they are symbols, not words, and translating them
        // would mean shipping a second set of icons.
        var literals = System.Text.RegularExpressions.Regex.Matches(window, "(?:Text|Content|PlaceholderText|Tip)=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .Where(value => !value.StartsWith('{'))
            .Where(value => value is not ("+" or "＋" or "×" or "✎" or "↑" or "↓" or "↻"))
            .ToList();

        Assert.Empty(literals);
    }

    private static List<string> LoadKeys(string file) => LoadValues(file).Select(entry => entry.Key).ToList();

    private static List<(string Key, string Value)> LoadValues(string file)
    {
        var path = FindRepositoryFile($"src/OllamaAgent.App/UI/Resources/{file}");
        Assert.NotNull(path);

        var document = XDocument.Load(path!);
        return document.Root!
            .Elements(XNamespace + "String")
            .Select(element => ((string?)element.Attribute(XNamespace + "Key") ?? string.Empty, element.Value))
            .Where(entry => entry.Item1.StartsWith("Strings.", StringComparison.Ordinal))
            .ToList();
    }

    private static string? FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
