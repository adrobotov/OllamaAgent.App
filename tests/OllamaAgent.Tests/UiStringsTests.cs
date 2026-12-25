using System.Text.RegularExpressions;
using System.Xml.Linq;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The two language files are the only place the windows and view models get their words from, so the test
/// checks the invariants a missing translation would break: the same key set in both files, every key
/// actually referenced by a window or a view model, and no untranslated label left in any window.
/// </summary>
public sealed class UiStringsTests
{
    private static readonly XNamespace XNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string[] WindowFiles =
    [
        "src/OllamaAgent.App/UI/MainWindow.axaml",
        "src/OllamaAgent.App/UI/SettingsWindow.axaml",
        "src/OllamaAgent.App/UI/ProjectWindow.axaml",
        "src/OllamaAgent.App/UI/PromptWindow.axaml",
        "src/OllamaAgent.App/UI/ToolApprovalWindow.axaml",
        "src/OllamaAgent.App/UI/PlanApprovalWindow.axaml",
        "src/OllamaAgent.App/UI/WorkflowWindow.axaml",
    ];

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
    public void EveryKeyIsReferencedByAWindowOrViewModel()
    {
        var sources = string.Join('\n', EnumerateUiSources().Select(File.ReadAllText));

        foreach (var key in LoadKeys("Strings.ru.axaml"))
            Assert.Contains(key, sources);
    }

    [Fact]
    public void EveryReferencedKeyExistsInTheDictionary()
    {
        var keys = LoadKeys("Strings.ru.axaml").ToHashSet(StringComparer.Ordinal);
        var referenced = new HashSet<string>(StringComparer.Ordinal);

        foreach (var source in EnumerateUiSources().Select(File.ReadAllText))
        {
            foreach (Match match in Regex.Matches(source, "Strings\\.[A-Za-z0-9_]+"))
                referenced.Add(match.Value);
        }

        Assert.NotEmpty(referenced);
        foreach (var key in referenced)
            Assert.Contains(key, keys);
    }

    [Fact]
    public void NoWindowKeepsUntranslatedLabels()
    {
        foreach (var window in WindowFiles)
        {
            var path = FindRepositoryFile(window);
            Assert.NotNull(path);

            // Only the glyph buttons are left as literals: they are symbols, not words, and translating
            // them would mean shipping a second set of icons.
            var literals = Regex.Matches(File.ReadAllText(path!), "(?:Text|Content|PlaceholderText|Tip)=\"([^\"]+)\"")
                .Select(match => match.Groups[1].Value)
                .Where(value => !value.StartsWith('{'))
                .Where(value => value is not ("+" or "＋" or "×" or "✎" or "↑" or "↓" or "↻" or "…" or "OK"))
                .Where(value => !Regex.IsMatch(value, "^[\\x00-\\x7F]*$"))
                .ToList();

            Assert.Empty(literals);
        }
    }

    private static IEnumerable<string> EnumerateUiSources()
    {
        var root = FindRepositoryDirectory("src/OllamaAgent.App/UI");
        Assert.NotNull(root);
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root!, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root!, "*.axaml", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{separator}Resources{separator}", StringComparison.Ordinal));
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

    private static string? FindRepositoryDirectory(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(candidate)) return candidate;
        }

        return null;
    }
}
