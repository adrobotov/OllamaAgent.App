using System.Text.Json;

namespace OllamaAgent.App;

public static class ConversationStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task<IReadOnlyList<ChatMessage>> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<ChatMessage>>(stream, Options, cancellationToken) ?? [];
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

    public static async Task SaveAsync(string path, IEnumerable<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, messages, Options, cancellationToken);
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
        var messages = await LoadAsync(sourcePath, cancellationToken);
        await SaveAsync(destinationPath, messages, cancellationToken);
    }

    public static async Task<string> ImportAsync(string sourcePath, string destinationDirectory, CancellationToken cancellationToken = default)
    {
        var messages = await LoadAsync(sourcePath, cancellationToken);
        Directory.CreateDirectory(destinationDirectory);
        var fileName = $"conversation-import-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        var destinationPath = Path.Combine(destinationDirectory, fileName);
        await SaveAsync(destinationPath, messages, cancellationToken);
        return destinationPath;
    }
}
