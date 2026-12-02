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
    IReadOnlyList<ChatMessage> Messages,
    int SchemaVersion = ConversationStore.CurrentSchemaVersion);

public static class ConversationStore
{
    public const int CurrentSchemaVersion = 2;
    public const int MaxConversationFileBytes = Constants.MaxConversationFileBytes;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    public static string NewConversationPath(string directory)
        => Path.Combine(directory, $"dialog-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");

    public static string RenamedConversationPath(string directory, string name)
        => Path.Combine(directory, $"{name}.json");

    public static async Task<IReadOnlyList<ChatMessage>> LoadAsync(string path, CancellationToken cancellationToken = default)
        => (await LoadDocumentAsync(path, cancellationToken).ConfigureAwait(false))?.Messages ?? [];

    public static async Task<ConversationDocument?> LoadDocumentAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;
        var info = new FileInfo(path);
        if (info.Length > MaxConversationFileBytes)
            throw new InvalidDataException($"Conversation file is too large: {info.Length} bytes.");

        var stream = File.OpenRead(path);
        try
        {
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (json.RootElement.ValueKind == JsonValueKind.Array)
            {
                var messages = json.RootElement.Deserialize<List<ChatMessage>>(Options) ?? [];
                var timestamp = File.GetLastWriteTimeUtc(path);
                return new(null, null, timestamp, timestamp, messages, 1);
            }

            var document = json.RootElement.Deserialize<ConversationDocument>(Options);
            if (document is null) return null;
            var hasSchemaVersion = json.RootElement.TryGetProperty("schemaVersion", out _)
                || json.RootElement.TryGetProperty("SchemaVersion", out _);
            var createdAt = document.CreatedAt == default ? File.GetCreationTimeUtc(path) : document.CreatedAt;
            var updatedAt = document.UpdatedAt == default ? File.GetLastWriteTimeUtc(path) : document.UpdatedAt;
            return document with
            {
                Messages = document.Messages ?? [],
                CreatedAt = createdAt,
                UpdatedAt = updatedAt,
                SchemaVersion = hasSchemaVersion ? document.SchemaVersion : 1
            };
        }
        finally
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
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
        var document = await LoadDocumentAsync(path, cancellationToken).ConfigureAwait(false);
        if (document is null) return Path.GetFileNameWithoutExtension(path);
        if (!string.IsNullOrWhiteSpace(document.Title)) return document.Title.Trim();
        var text = document.Messages.FirstOrDefault(message => message.Role == MessageRole.User)?.Content;
        if (string.IsNullOrWhiteSpace(text)) return Path.GetFileNameWithoutExtension(path);
        var normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= Constants.MaxDisplayNameLength ? normalized : normalized[..Constants.MaxDisplayNameTruncatedLength] + "...";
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
            catch (InvalidDataException) { }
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
            IReadOnlyList<ChatMessage> messages;
            try { messages = await LoadAsync(summary.Path, cancellationToken).ConfigureAwait(false); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            catch (JsonException) { continue; }
            catch (InvalidDataException) { continue; }

            if (summary.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || messages.Any(message => message.Content.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                matches.Add(summary);
        }
        return matches;
    }

    public static Task SaveAsync(string path, IEnumerable<ChatMessage> messages, CancellationToken cancellationToken = default)
        => SaveValueAsync(path, messages.ToArray(), cancellationToken);

    public static Task SaveDocumentAsync(string path, ConversationDocument document, CancellationToken cancellationToken = default)
        => SaveValueAsync(path, document, cancellationToken);

    public static async Task<bool> MigrateLegacyAsync(string legacyPath, string destinationPath, string? projectId = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(legacyPath) || File.Exists(destinationPath)) return false;
        var document = await LoadDocumentAsync(legacyPath, cancellationToken).ConfigureAwait(false);
        if (document is null || document.Messages.Count == 0) return false;
        await SaveDocumentAsync(destinationPath, document with
        {
            ProjectId = projectId ?? document.ProjectId,
            UpdatedAt = DateTimeOffset.UtcNow,
            SchemaVersion = CurrentSchemaVersion
        }, cancellationToken).ConfigureAwait(false);
        File.Delete(legacyPath);
        return true;
    }

    private static async Task SaveValueAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        await WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Synchronous Dispose: FileStream.DisposeAsync posts its continuation to the current
            // SynchronizationContext, which deadlocks callers that block on these file operations.
            using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
        finally
        {
            WriteLock.Release();
        }
    }

    public static Task RenameAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(sourcePath, destinationPath);
        return Task.CompletedTask;
    }

    public static async Task UpdateTitleAsync(string path, string? title, CancellationToken cancellationToken = default)
    {
        var document = await LoadDocumentAsync(path, cancellationToken).ConfigureAwait(false);
        if (document is null) return;
        await SaveDocumentAsync(path, document with
        {
            Title = title,
            UpdatedAt = DateTimeOffset.UtcNow,
            SchemaVersion = CurrentSchemaVersion
        }, cancellationToken).ConfigureAwait(false);
    }

    public static Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(path);
        return Task.CompletedTask;
    }

    public static async Task ExportAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
    {
        var document = await LoadDocumentAsync(sourcePath, cancellationToken).ConfigureAwait(false)
            ?? new ConversationDocument(null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], CurrentSchemaVersion);
        await SaveDocumentAsync(destinationPath, document with { SchemaVersion = CurrentSchemaVersion }, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ImportAsync(string sourcePath, string destinationDirectory, string? projectId = null, CancellationToken cancellationToken = default)
    {
        var document = await LoadDocumentAsync(sourcePath, cancellationToken).ConfigureAwait(false)
            ?? new ConversationDocument(null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], CurrentSchemaVersion);
        Directory.CreateDirectory(destinationDirectory);
        var fileName = $"conversation-import-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json";
        var destinationPath = Path.Combine(destinationDirectory, fileName);
        await SaveDocumentAsync(destinationPath, document with
        {
            ProjectId = projectId ?? document.ProjectId,
            UpdatedAt = DateTimeOffset.UtcNow,
            SchemaVersion = CurrentSchemaVersion
        }, cancellationToken).ConfigureAwait(false);
        return destinationPath;
    }
}
