using System.Text.Encodings.Web;
using System.Text.Json;

namespace OllamaAgent.App;

public interface IAppLogger
{
    void Info(string message, string? category = null);
    void Warning(string message, string? category = null);
    void Error(string message, Exception? exception = null, string? category = null);
}

public sealed class NullAppLogger : IAppLogger
{
    public static NullAppLogger Instance { get; } = new();

    public void Info(string message, string? category = null) { }
    public void Warning(string message, string? category = null) { }
    public void Error(string message, Exception? exception = null, string? category = null) { }
}

public sealed class FileAppLogger(string path) : IAppLogger
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // Static so the process-wide logger and the window's logger serialize into the same file.
    private static readonly object _sync = new();

    public void Info(string message, string? category = null) => Write("info", message, null, category);
    public void Warning(string message, string? category = null) => Write("warning", message, null, category);
    public void Error(string message, Exception? exception = null, string? category = null) => Write("error", message, exception, category);

    private void Write(string level, string message, Exception? exception, string? category)
    {
        try
        {
            var entry = new LogEntry(DateTimeOffset.UtcNow, level, category, message, exception?.ToString());
            var line = JsonSerializer.Serialize(entry, Options);
            lock (_sync)
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }

    private sealed record LogEntry(DateTimeOffset Timestamp, string Level, string? Category, string Message, string? Exception);
}
