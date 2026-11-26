using System.Text.Json;

namespace OllamaAgent.App;

public sealed record ConversationSummary(string Path, string DisplayName)
{
    public override string ToString() => DisplayName;
}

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
        using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<ChatMessage>>(stream, Options, cancellationToken).ConfigureAwait(false) ?? [];
    }

    public static Task<IReadOnlyList<string>> ListAsync(string directory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(directory)) return Task.FromResult<IReadOnlyList<string>>([]);
        IReadOnlyList<string> files = Directory.EnumerateFiles(directory, "conversation*.json")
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
