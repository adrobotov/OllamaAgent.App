using Microsoft.Data.Sqlite;

namespace OllamaAgent.App;

/// <summary>
/// SQLite FTS5 index for documentation search. Indexes files by path and last-write time so only changed
/// files are re-indexed; queries use FTS5 MATCH for fast full-text search across the project.
/// </summary>
public sealed class DocumentationIndex : IDisposable
{
    private readonly string _databasePath;
    private readonly SqliteConnection _connection;
    private bool _disposed;

    public DocumentationIndex(string databasePath)
    {
        _databasePath = databasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath) ?? throw new ArgumentException("Invalid database path", nameof(databasePath)));
        _connection = new SqliteConnection($"Data Source={databasePath}");
        _connection.Open();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            CREATE VIRTUAL TABLE IF NOT EXISTS docs USING fts5(
                path UNINDEXED,
                content,
                mtime UNINDEXED
            );
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Re-indexes a file if it is newer than the stored mtime or not yet indexed. Returns true when the file
    /// was added or updated.
    /// </summary>
    public bool IndexFile(string path, DateTimeOffset lastWriteTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var check = _connection.CreateCommand();
        check.CommandText = "SELECT mtime FROM docs WHERE path = $path";
        check.Parameters.AddWithValue("$path", path);
        var existing = check.ExecuteScalar();
        if (existing is not null)
        {
            var existingTime = DateTime.Parse((string)existing, null, System.Globalization.DateTimeStyles.RoundtripKind);
            if (existingTime >= lastWriteTime) return false;
        }

        using var insert = _connection.CreateCommand();
        insert.CommandText = existing is null
            ? "INSERT INTO docs (path, content, mtime) VALUES ($path, $content, $mtime)"
            : "UPDATE docs SET content = $content, mtime = $mtime WHERE path = $path";
        insert.Parameters.AddWithValue("$path", path);
        insert.Parameters.AddWithValue("$content", ReadFileContent(path));
        insert.Parameters.AddWithValue("$mtime", lastWriteTime.ToString("O"));
        insert.ExecuteNonQuery();
        return true;
    }

    /// <summary>
    /// Removes a file from the index. Returns true when the file was present.
    /// </summary>
    public bool RemoveFile(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM docs WHERE path = $path";
        command.Parameters.AddWithValue("$path", path);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Searches the index for the query and returns up to <paramref name="limit"/> matches with line numbers.
    /// </summary>
    public IReadOnlyList<(string Path, int LineNumber, string Line)> Search(string query, int limit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(query)) return [];

        using var command = _connection.CreateCommand();
        // FTS5 MATCH requires escaping special characters; we wrap the query in double quotes to treat it as a phrase.
        command.CommandText = """
            SELECT path, content FROM docs WHERE docs MATCH $query LIMIT 1000
            """;
        command.Parameters.AddWithValue("$query", "\"" + query.Replace("\"", "\"\"") + "\"");

        var results = new List<(string, int, string)>();
        using var reader = command.ExecuteReader();
        while (reader.Read() && results.Count < limit)
        {
            var path = reader.GetString(0);
            var content = reader.GetString(1);
            var lineNumber = 1;
            foreach (var line in content.Split('\n'))
            {
                if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add((path, lineNumber, line.Trim()));
                    if (results.Count >= limit) break;
                }
                lineNumber++;
            }
        }
        return results;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _connection.Dispose();
    }

    private static string ReadFileContent(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: false);
            return reader.ReadToEnd();
        }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }
}
