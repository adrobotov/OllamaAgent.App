using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class DocumentationIndexTests : IDisposable
{
    private readonly string _databasePath;
    private readonly List<string> _tempFiles = [];

    public DocumentationIndexTests()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-docs-index-");
        _databasePath = Path.Combine(root.FullName, "index.db");
    }

    public void Dispose()
    {
        foreach (var file in _tempFiles)
        {
            try { File.Delete(file); } catch (IOException) { }
        }
        var directory = new DirectoryInfo(Path.GetDirectoryName(_databasePath)!);
        if (directory.Exists)
        {
            try { directory.Delete(true); } catch (IOException) { }
        }
    }

    private string CreateTempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "ollama-agent-docs-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content);
        _tempFiles.Add(path);
        return path;
    }

    [Fact]
    public void IndexFile_AddsNewFileToIndex()
    {
        var file = CreateTempFile("test file content");
        using var index = new DocumentationIndex(_databasePath);
        var added = index.IndexFile(file, DateTimeOffset.UtcNow);
        Assert.True(added);
    }

    [Fact]
    public void IndexFile_DoesNotReindexUnchangedFile()
    {
        var file = CreateTempFile("content");
        using var index = new DocumentationIndex(_databasePath);
        var time = DateTimeOffset.UtcNow;
        Assert.True(index.IndexFile(file, time));
        Assert.False(index.IndexFile(file, time));
    }

    [Fact]
    public void IndexFile_ReindexesWhenFileIsNewer()
    {
        var file = CreateTempFile("old content");
        using var index = new DocumentationIndex(_databasePath);
        var oldTime = DateTimeOffset.UtcNow.AddHours(-1);
        Assert.True(index.IndexFile(file, oldTime));
        File.WriteAllText(file, "new content");
        Assert.True(index.IndexFile(file, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void RemoveFile_RemovesIndexedFile()
    {
        var file = CreateTempFile("content");
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);
        Assert.True(index.RemoveFile(file));
        Assert.False(index.RemoveFile(file));
    }

    [Fact]
    public void Search_FindsMatchedContent()
    {
        var file = CreateTempFile("the quick brown fox");
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);
        var results = index.Search("quick", 10);
        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Line.Contains("quick"));
    }

    [Fact]
    public void Search_ReturnsEmptyForBlankQuery()
    {
        using var index = new DocumentationIndex(_databasePath);
        Assert.Empty(index.Search("", 10));
        Assert.Empty(index.Search("   ", 10));
    }

    [Fact]
    public void Search_RespectsLimit()
    {
        var file = CreateTempFile(string.Join('\n', Enumerable.Range(1, 20).Select(i => $"line {i} has keyword")));
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);
        var results = index.Search("keyword", 5);
        Assert.True(results.Count <= 5);
    }

    [Fact]
    public void Dispose_MarksDisposedAndThrowsOnUse()
    {
        var index = new DocumentationIndex(_databasePath);
        index.Dispose();
        Assert.Throws<ObjectDisposedException>(() => index.IndexFile("x", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void IndexedPaths_And_Count_ListWhatTheIndexHolds()
    {
        var first = CreateTempFile("first document");
        var second = CreateTempFile("second document");
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(first, DateTimeOffset.UtcNow);
        index.IndexFile(second, DateTimeOffset.UtcNow);

        Assert.Equal(2, index.Count);
        Assert.Equal(new[] { first, second }.OrderBy(p => p).ToArray(), index.IndexedPaths().OrderBy(p => p).ToArray());

        index.RemoveFile(first);
        Assert.Equal(new[] { second }, index.IndexedPaths());
    }

    [Fact]
    public void IndexFile_StoresOnlyTheFirstMegabyteOfALargeDocument()
    {
        var padding = new string('x', 8192);
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("headmarker line");
        while (builder.Length <= Constants.MaxIndexedDocumentBytes) builder.AppendLine(padding);
        builder.AppendLine("tailmarker line");
        var file = CreateTempFile(builder.ToString());
        Assert.True(new FileInfo(file).Length > Constants.MaxIndexedDocumentBytes);

        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);

        Assert.NotEmpty(index.Search("headmarker", 5));
        Assert.Empty(index.Search("tailmarker", 5));
    }

    [Fact]
    public void Search_ZeroLimitReturnsNothingWithoutTouchingTheQuery()
    {
        var file = CreateTempFile("keyword here");
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);

        Assert.Empty(index.Search("keyword", 0));
        Assert.Empty(index.Search("keyword", -1));
    }

    [Fact]
    public void Search_CapsTheLimitAtTheDocumentedMaximum()
    {
        var file = CreateTempFile(string.Join('\n', Enumerable.Range(1, Constants.MaxDocsSearchMatches + 20).Select(i => $"row {i} keyword")));
        using var index = new DocumentationIndex(_databasePath);
        index.IndexFile(file, DateTimeOffset.UtcNow);

        Assert.Equal(Constants.MaxDocsSearchMatches, index.Search("keyword", 10_000).Count);
    }
}
