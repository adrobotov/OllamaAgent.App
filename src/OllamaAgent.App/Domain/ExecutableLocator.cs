using System.Runtime.InteropServices;

namespace OllamaAgent.App;

/// <summary>
/// Locates executables for the command, terminal, toolchain and build tools, and states which ones the
/// agent is allowed to run at all.
/// </summary>
/// <remarks>
/// Nothing here starts a process. Resolution is deliberately PATH-based: the build and command tools
/// accept a bare tool name, never a path, so that the allowlist below cannot be sidestepped by naming a
/// binary directly.
/// </remarks>
internal static class ExecutableLocator
{
    private static readonly string[] WindowsPathExtensions = [".exe", ".cmd", ".bat"];

    /// <summary>Names the build and toolchain tools may resolve, matched case-insensitively.</summary>
    public static IReadOnlyList<string> KnownBuildTools { get; } =
    [
        "dotnet", "msbuild", "cl", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm",
        "python", "python3", "cmake", "make"
    ];

    /// <summary>
    /// True only for a bare name on the allowlist. A separator in the token means the caller tried to
    /// name a binary directly, which bypasses the list.
    /// </summary>
    public static bool IsKnownBuildTool(string tool)
        => !string.IsNullOrWhiteSpace(tool)
            && tool.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0
            && KnownBuildTools.Contains(tool, StringComparer.OrdinalIgnoreCase);

    /// <summary>Finds <paramref name="executable"/> on PATH, trying Windows extensions as a fallback.</summary>
    public static string? FindOnPath(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate)) return candidate;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                foreach (var extension in WindowsPathExtensions)
                    if (File.Exists(candidate + extension)) return candidate + extension;
        }
        return null;
    }

    /// <summary>
    /// Resolves a command token: a path-shaped token must exist as given, a bare name must be on PATH.
    /// </summary>
    public static string? ResolveExecutable(string token)
    {
        if (token.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
            return File.Exists(token) ? Path.GetFullPath(token) : null;
        return FindOnPath(token);
    }

    /// <summary>Lists the known compilers and build tools actually present on PATH.</summary>
    public static string DiscoverToolchain()
    {
        var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? new[] { "dotnet", "msbuild", "cl", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm", "python", "cmake", "make" }
            : new[] { "dotnet", "gcc", "clang", "go", "rustc", "cargo", "javac", "node", "npm", "python3", "cmake", "make" };
        var found = candidates.Select(tool => (Name: tool, Path: FindOnPath(tool))).Where(item => item.Path is not null).Select(item => $"{item.Name}: {item.Path}").ToArray();
        return found.Length == 0 ? "No known compilers or build tools found on PATH." : string.Join(Environment.NewLine, found);
    }

    /// <summary>Describes the execution model in the tool description, so the model does not emit shell syntax.</summary>
    public static string PlatformCommandGuidance()
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "Windows. Commands run directly without a shell; shell operators (&, ;, |, $, <, >) and newlines are rejected. Use one command per tool call; use filesystem tools for files and directories. Compilers and build tools are available through the toolchain and build tools."
            : $"{RuntimeInformation.OSDescription}. Commands run directly without a shell; shell operators (&, ;, |, $, <, >) and newlines are rejected. Use one command per tool call; use filesystem tools for files and directories. Use the toolchain and build tools for compiler invocations.";
}
