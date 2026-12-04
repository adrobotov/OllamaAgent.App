using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>
/// The workspace the user left: the active project, the open conversation file and the conversation scroll
/// offset. Only the conversation file <em>name</em> is stored so the state stays valid across machines.
/// </summary>
public sealed record SessionState(
    string? ProjectId = null,
    string? ConversationFile = null,
    double ScrollOffset = 0,
    int SchemaVersion = SessionStore.CurrentSchemaVersion);

/// <summary>Persists <see cref="SessionState"/> with the same atomic, tolerant approach as the other stores.</summary>
public static class SessionStore
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Loads the last session; a missing, corrupt or unreadable file yields an empty session.</summary>
    public static async Task<SessionState> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var state = JsonSerializer.Deserialize<SessionState>(json, Options);
            if (state is null) return new();
            return state with
            {
                ConversationFile = string.IsNullOrWhiteSpace(state.ConversationFile) ? null : Path.GetFileName(state.ConversationFile),
                ScrollOffset = double.IsFinite(state.ScrollOffset) ? Math.Max(0, state.ScrollOffset) : 0,
                SchemaVersion = CurrentSchemaVersion
            };
        }
        catch (JsonException) { return new(); }
        catch (IOException) { return new(); }
        catch (UnauthorizedAccessException) { return new(); }
    }

    public static Task SaveAsync(string path, SessionState state, CancellationToken cancellationToken = default)
        => AtomicFileStore.WriteAsync(path, state with { SchemaVersion = CurrentSchemaVersion }, Options, cancellationToken);
}
