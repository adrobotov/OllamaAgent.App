using System.Runtime.InteropServices;

namespace OllamaAgent.App;

/// <summary>
/// Resolves a tool-supplied path and decides whether it stays inside the directories the policy allows.
/// </summary>
/// <remarks>
/// Symlinks are resolved before the comparison, otherwise a link inside an allowed directory could point
/// anywhere. The error message still distinguishes the two failure shapes, because "the literal path was
/// fine but a link escaped it" is worth telling the user about separately from a plain outside path.
/// </remarks>
internal static class PathGuard
{
    /// <summary>Windows paths are case-insensitive; on Unix the case is part of the name.</summary>
    private static readonly StringComparison PathComparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>
    /// Roots <paramref name="value"/> at <paramref name="workingDirectory"/>, follows reparse points and
    /// rejects the result when it lands outside <paramref name="allowedDirectories"/>.
    /// </summary>
    /// <returns>The resolved path plus an error message, or a null error when the path is allowed.</returns>
    internal static (string FullPath, string? Error) Resolve(
        string value,
        IReadOnlyList<string> allowedDirectories,
        string? workingDirectory,
        bool unrestricted)
    {
        var path = Path.GetFullPath(value, workingDirectory ?? Environment.CurrentDirectory);
        var resolvedPath = ResolveExistingLinks(path);
        if (!unrestricted && allowedDirectories.Count > 0 && !allowedDirectories.Any(directory => IsWithin(resolvedPath, directory)))
            return (resolvedPath, DescribeOutsidePath(path, allowedDirectories));
        return (resolvedPath, null);
    }

    /// <summary>True when <paramref name="fullPath"/> is <paramref name="fullAllowed"/> or below it.</summary>
    internal static bool IsWithinFullPath(string fullPath, string fullAllowed)
        => fullPath.Equals(fullAllowed.TrimEnd(Path.DirectorySeparatorChar), PathComparison)
            || fullPath.StartsWith(fullAllowed, PathComparison);

    private static bool IsWithin(string path, string allowedDirectory)
    {
        var fullAllowed = Path.GetFullPath(ResolveExistingLinks(allowedDirectory)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return IsWithinFullPath(Path.GetFullPath(path), fullAllowed);
    }

    private static bool IsWithinLiteral(string path, string allowedDirectory)
    {
        var fullAllowed = Path.GetFullPath(allowedDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return IsWithinFullPath(Path.GetFullPath(path), fullAllowed);
    }

    private static string DescribeOutsidePath(string path, IReadOnlyList<string> allowedDirectories)
    {
        var literalInside = allowedDirectories.Any(directory => IsWithinLiteral(path, directory));
        return literalInside
            ? $"Symbolic link in path resolves outside allowed directories: {path}"
            : $"Path is outside allowed directories: {path}";
    }

    /// <summary>Walks the path component by component, replacing every reparse point with its target.</summary>
    private static string ResolveExistingLinks(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo? info = Directory.Exists(current) ? new DirectoryInfo(current) : File.Exists(current) ? new FileInfo(current) : null;
            if (info is null || !info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null) current = Path.GetFullPath(target.FullName);
        }

        return current;
    }
}
