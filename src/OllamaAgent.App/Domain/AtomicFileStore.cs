using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>
/// Serializes small JSON state files (settings, projects) with the same guarantees the conversation
/// store relies on: one writer at a time, a temporary file next to the target and an atomic replace.
/// </summary>
/// <remarks>
/// The temporary file is deleted in <c>finally</c> but the delete is guarded: a failing cleanup must not
/// hide the original write error, which is the whole point of keeping the write path short and explicit.
/// </remarks>
internal static class AtomicFileStore
{
    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    public static async Task WriteAsync<T>(string path, T value, JsonSerializerOptions options, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        await WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, value, options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            WriteLock.Release();
        }
    }
}
