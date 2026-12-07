using Microsoft.Data.Sqlite;

namespace OllamaAgent.App;

/// <summary>
/// SQLite FTS5 index for documentation search. Indexes files by path and last-write time so only changed
/// files are re-indexed; queries use FTS5 MATCH for fast full-text search across the project.
/// </summary>
/// <remarks>
/// A single <see cref="SqliteConnection"/> is not thread-safe, so every command runs under <see cref="_sync"/>.
/// </remarks>
public sealed class DocumentationIndex : IDisposable
{
    private readonly string _databasePath;
    private readonly SqliteConnection _connection;
    private readonly object _sync = new();
    private bool _disposed;

    public DocumentationIndex(string databasePath)
    {
        _databasePath = databasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath) ?? throw new ArgumentException("Invalid database path", nameof(databasePath)));
        _connection = new SqliteConnection($"Data Source={databasePath}");
        _connection.Open();
        EnsureSchema();
    }

    /// <summary>Path of the SQLite file backing this index.</summary>
    public string DatabasePath => _databasePath;

    private void EnsureSchema()
    {
        lock (_sync)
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
    }

    /// <summary>
    /// Re-indexes a file if it is newer than the stored mtime or not yet indexed. Returns true when the file
    /// was added or updated.
    /// </summary>
    public bool IndexFile(string path, DateTimeOffset lastWriteTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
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
    }

    /// <summary>
    /// Removes a file from the index. Returns true when the file was present.
    /// </summary>
    public bool RemoveFile(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM docs WHERE path = $path";
            command.Parameters.AddWithValue("$path", path);
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Paths currently held by the index; used to drop entries for files that no longer exist.</summary>
    public IReadOnlyList<string> IndexedPaths()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT path FROM docs";
            using var reader = command.ExecuteReader();
            var paths = new List<string>();
            while (reader.Read()) paths.Add(reader.GetString(0));
            return paths;
        }
    }

    /// <summary>Number of files held by the index.</summary>
    public int Count
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            lock (_sync)
            {
                using var command = _connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM docs";
                return Convert.ToInt32(command.ExecuteScalar());
            }
        }
    }

    /// <summary>
    /// Searches the index for the query and returns up to <paramref name="limit"/> matches with line numbers.
    /// </summary>
    public IReadOnlyList<(string Path, int LineNumber, string Line)> Search(string query, int limit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(query) || limit <= 0) return [];

        var rowLimit = Math.Min(limit, Constants.MaxDocsSearchMatches);
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            // FTS5 MATCH requires escaping special characters; we wrap the query in double quotes to treat it as a phrase.
            command.CommandText = "SELECT path, content FROM docs WHERE docs MATCH $query LIMIT $limit";
            command.Parameters.AddWithValue("$query", "\"" + query.Replace("\"", "\"\"") + "\"");
            command.Parameters.AddWithValue("$limit", rowLimit);

            var results = new List<(string, int, string)>();
            using var reader = command.ExecuteReader();
            while (reader.Read() && results.Count < rowLimit)
            {
                var path = reader.GetString(0);
                var content = reader.GetString(1);
                var lineNumber = 1;
                foreach (var line in content.Split('\n'))
                {
                    if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add((path, lineNumber, line.Trim()));
                        if (results.Count >= rowLimit) break;
                    }
                    lineNumber++;
                }
            }
            return results;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_sync) _connection.Dispose();
    }

    /// <summary>
    /// Reads at most <see cref="Constants.MaxIndexedDocumentBytes"/> of a document, so a generated or
    /// huge file cannot blow the index up. An unreadable file is indexed as empty.
    /// </summary>
    private static string ReadFileContent(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length == 0) return string.Empty;
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: false);
            var builder = new System.Text.StringBuilder();
            var buffer = new char[4096];
            while (builder.Length <= Constants.MaxIndexedDocumentBytes)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read == 0) break;
                builder.Append(buffer, 0, read);
            }

            return builder.Length > Constants.MaxIndexedDocumentBytes
                ? builder.ToString(0, Constants.MaxIndexedDocumentBytes)
                : builder.ToString();
        }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }
}
