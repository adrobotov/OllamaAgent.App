using System.Text.Json;

namespace OllamaAgent.App;

public sealed record ConversationSummary(string Path, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record ConversationDocument(
    string? ProjectId,
    string? Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ChatMessage> Messages);

public static class ConversationStore
{
    public static string NewConversationPath(string directory)
        => Path.Combine(directory, $"dialog-{DateTime.Now:yyyyMMdd-HHmmss}.json");

    public static string RenamedConversationPath(string directory, string name)
        => Path.Combine(directory, $"{name}.json");

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task<IReadOnlyList<ChatMessage>> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return [];
        return (await LoadDocumentAsync(path, cancellationToken).ConfigureAwait(false))?.Messages ?? [];
    }

    public static async Task<ConversationDocument?> LoadDocumentAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (json.RootElement.ValueKind == JsonValueKind.Array)
        {
            var messages = json.RootElement.Deserialize<List<ChatMessage>>(Options) ?? [];
            var timestamp = File.GetLastWriteTimeUtc(path);
            return new(null, null, timestamp, timestamp, messages);
        }
        return json.RootElement.Deserialize<ConversationDocument>(Options);
    }

    public static Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(directory)) return Task.FromResult<IReadOnlyList<string>>([]);
        IReadOnlyList<string> files = Directory.EnumerateFiles(directory, "*.json")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToArray();
        return Task.FromResult(files);
    }

    public static async Task<string> GetDisplayNameAsync(string path, CancellationToken cancellationToken = default)
    {
        var messages = await LoadAsync(path, cancellationToken).ConfigureAwait(false);
        var text = messages.FirstOrDefault(message => message.Role == MessageRole.User)?.Content;
        if (string.IsNullOrWhiteSpace(text)) return Path.GetFileNameWithoutExtension(path);
        var normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= 60 ? normalized : normalized[..57] + "...";
    }

    public static async Task<IReadOnlyList<ConversationSummary>> ListSummariesAsync(string directory, CancellationToken cancellationToken = default)
    {
        var files = await ListAsync(directory, cancellationToken).ConfigureAwait(false);
        var summaries = new List<ConversationSummary>(files.Count);
        foreach (var file in files)
        {
            var path = Path.Combine(directory, file);
            try { summaries.Add(new ConversationSummary(path, await GetDisplayNameAsync(path, cancellationToken).ConfigureAwait(false))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (JsonException) { }
        }
        return summaries;
    }

    public static async Task<IReadOnlyList<ConversationSummary>> SearchAsync(string directory, string? query, CancellationToken cancellationToken = default)
    {
        var summaries = await ListSummariesAsync(directory, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(query)) return summaries;
        var needle = query.Trim();
        var matches = new List<ConversationSummary>();
        foreach (var summary in summaries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var messages = await LoadAsync(summary.Path, cancellationToken).ConfigureAwait(false);
            if (summary.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || messages.Any(message => message.Content.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                matches.Add(summary);
        }
        return matches;
    }

    public static async Task SaveAsync(string path, IEnumerable<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, messages, Options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally { File.Delete(temporaryPath); }
    }

    public static Task SaveDocumentAsync(string path, ConversationDocument document, CancellationToken cancellationToken = default)
        => SaveValueAsync(path, document, cancellationToken);

    public static async Task<bool> MigrateLegacyAsync(string legacyPath, string destinationPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(legacyPath) || File.Exists(destinationPath)) return false;
        var messages = await LoadAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        if (messages.Count == 0) return false;
        await SaveAsync(destinationPath, messages, cancellationToken).ConfigureAwait(false);
        File.Delete(legacyPath);
        return true;
    }

    private static async Task SaveValueAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally { File.Delete(temporaryPath); }
    }

    public static Task RenameAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(sourcePath, destinationPath);
        return Task.CompletedTask;
    }

    public static Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(path);
        return Task.CompletedTask;
    }

    public static async Task ExportAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
    {
        var messages = await LoadAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        await SaveAsync(destinationPath, messages, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ImportAsync(string sourcePath, string destinationDirectory, CancellationToken cancellationToken = default)
    {
        var messages = await LoadAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(destinationDirectory);
        var fileName = $"conversation-import-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        var destinationPath = Path.Combine(destinationDirectory, fileName);
        await SaveAsync(destinationPath, messages, cancellationToken).ConfigureAwait(false);
        return destinationPath;
    }
}
