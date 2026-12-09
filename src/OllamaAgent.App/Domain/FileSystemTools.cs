using static OllamaAgent.App.ShellArgumentParser;
using static OllamaAgent.App.ToolArgumentParser;

namespace OllamaAgent.App;

/// <summary>
/// The filesystem tool handlers. The seam that lets tool-dispatch tests check how a tool name maps onto a
/// filesystem operation without touching a real disk.
/// </summary>
public interface IFileSystemService
{
    Task<ToolResult> ListOrReadAsync(string argument, CancellationToken cancellationToken);

    Task<ToolResult> ReadAsync(string argument, CancellationToken cancellationToken);

    Task<ToolResult> WriteAsync(string argument, CancellationToken cancellationToken);

    Task<ToolResult> MakeDirectoryAsync(string argument, CancellationToken cancellationToken);
}

/// <summary>
/// The filesystem/file tools: list a directory, read and write text files, create directories.
/// </summary>
/// <remarks>
/// Path approval lives in <see cref="PathGuard"/> and output sizing in the caller, so this class receives
/// both as delegates instead of owning a <see cref="ToolPolicy"/>. Keeping the policy outside means the
/// allowed-directory rules cannot drift apart between the filesystem tools and the rest.
/// </remarks>
internal sealed class FileSystemTools(
    Func<string, (string FullPath, string? Error)> resolvePath,
    ToolOutputLimiter output) : IFileSystemService
{
    private const int DirectoryListingLimit = 100;

    /// <summary>Lists a directory or returns a file body, depending on what the path points at.</summary>
    public async Task<ToolResult> ListOrReadAsync(string argument, CancellationToken cancellationToken)
    {
        argument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(argument)) return new(false, "Filesystem argument is required.");
        var allowed = resolvePath(argument);
        if (allowed.Error is not null) return new(false, allowed.Error);
        var path = allowed.FullPath;
        if (Directory.Exists(path)) return new(true, string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(path).Take(DirectoryListingLimit)));
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            using var reader = new StreamReader(stream);
            return new(true, await output.ReadLimitedAsync(reader, cancellationToken));
        }
        return new(false, $"Path not found: {path}");
    }

    public async Task<ToolResult> ReadAsync(string argument, CancellationToken cancellationToken)
    {
        var pathArgument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(pathArgument)) return new(false, "File path is required.");
        var path = resolvePath(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        if (!File.Exists(path.FullPath)) return new(false, $"File not found: {path.FullPath}");
        if (Directory.Exists(path.FullPath)) return new(false, $"Path is a directory, not a file: {path.FullPath}");
        using var stream = File.OpenRead(path.FullPath);
        using var reader = new StreamReader(stream);
        return new(true, await output.ReadLimitedAsync(reader, cancellationToken));
    }

    public async Task<ToolResult> WriteAsync(string argument, CancellationToken cancellationToken)
    {
        if (!TryGetJsonStringProperties(argument, out var pathArgument, out var content, "path", "content"))
            return new(false, "Filesystem write requires JSON with string properties 'path' and 'content'.");

        var path = resolvePath(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        var directory = Path.GetDirectoryName(path.FullPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path.FullPath, content, cancellationToken);
        return new(true, $"Wrote {content.Length} characters to {path.FullPath}");
    }

    public Task<ToolResult> MakeDirectoryAsync(string argument, CancellationToken cancellationToken)
    {
        var pathArgument = GetStructuredArgument(argument, "path");
        if (string.IsNullOrWhiteSpace(pathArgument)) return Task.FromResult(new ToolResult(false, "Filesystem directory path is required."));
        var path = resolvePath(pathArgument);
        if (path.Error is not null) return Task.FromResult(new ToolResult(false, path.Error));
        Directory.CreateDirectory(path.FullPath);
        return Task.FromResult(new ToolResult(true, $"Created directory {path.FullPath}"));
    }
}
