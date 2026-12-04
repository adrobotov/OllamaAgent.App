using System.Xml.Linq;

namespace OllamaAgent.App;

/// <summary>
/// Reads a project directory for the project_analyzer and project_docs_search tools. Pure inspection:
/// nothing here starts a process or writes to disk.
/// </summary>
internal static class ProjectScanner
{
    private static readonly string[] ProjectFileExtensions = [".csproj", ".slnx", ".sln"];

    private static readonly string[] DocumentationExtensions =
    [
        ".md", ".markdown", ".txt", ".rst", ".cs", ".csproj", ".sln", ".slnx",
        ".json", ".yaml", ".yml", ".xml", ".config"
    ];

    /// <summary>
    /// Builds the analyzer report for an already validated root directory.
    /// </summary>
    public static string Analyze(string root, CancellationToken cancellationToken)
    {
        var lines = new List<string> { $"Project: {root}" };
        var entries = EnumerateProjectEntries(root, cancellationToken).Take(200).ToArray();
        lines.Add($"Entries: {entries.Length}");
        lines.AddRange(entries.Select(entry => $"- {Path.GetRelativePath(root, entry)}"));
        var projectFiles = entries.Where(File.Exists)
            .Where(file => ProjectFileExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .ToArray();
        lines.Add("Project files:");
        lines.AddRange(projectFiles.Select(file => $"- {Path.GetRelativePath(root, file)}"));
        foreach (var projectFile in projectFiles.Where(file => Path.GetExtension(file).Equals(".csproj", StringComparison.OrdinalIgnoreCase)))
            lines.AddRange(ReadProjectMetadata(projectFile, root));
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Returns the documentation matches for <paramref name="query"/>, capped at 50 lines.
    /// </summary>
    public static async Task<string> SearchDocumentationAsync(string root, string query, int fileLimit, CancellationToken cancellationToken)
    {
        var results = new List<string>();
        foreach (var file in EnumerateProjectEntries(root, cancellationToken).Where(File.Exists).Take(fileLimit))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDocumentationFile(file)) continue;
            try
            {
                var lineNumber = 0;
                await foreach (var line in File.ReadLinesAsync(file, cancellationToken))
                {
                    lineNumber++;
                    if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add($"{Path.GetRelativePath(root, file)}:{lineNumber}: {line.Trim()}");
                        if (results.Count >= 50) return string.Join(Environment.NewLine, results);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return results.Count == 0 ? "No matching documentation found." : string.Join(Environment.NewLine, results);
    }

    /// <summary>
    /// Walks the tree breadth-first, skipping VCS, build and dependency folders and refusing to follow
    /// reparse points, which can resolve outside the allowed project root.
    /// </summary>
    public static IEnumerable<string> EnumerateProjectEntries(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(directory).ToArray(); }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }
            foreach (var entry in entries.Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                if (attributes.HasFlag(FileAttributes.ReparsePoint)) continue;

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    var name = Path.GetFileName(entry);
                    if (name is ".git" or "bin" or "obj" or "node_modules") continue;
                    yield return entry;
                    pending.Push(entry);
                }
                else yield return entry;
            }
        }
    }

    public static bool IsDocumentationFile(string path)
        => DocumentationExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> ReadProjectMetadata(string projectFile, string root)
    {
        var lines = new List<string>();
        try
        {
            using var stream = File.OpenRead(projectFile);
            var document = XDocument.Load(stream, LoadOptions.None);
            // A property can appear in several conditional PropertyGroups (Debug/Release), so the last
            // declaration wins instead of ToDictionary throwing on the duplicate key.
            var properties = document.Descendants().Where(node => node.Parent?.Name.LocalName == "PropertyGroup")
                .GroupBy(node => node.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last().Value.Trim(), StringComparer.OrdinalIgnoreCase);
            var frameworks = properties.TryGetValue("TargetFrameworks", out var multiple) ? multiple : properties.GetValueOrDefault("TargetFramework", "unknown");
            var isTest = properties.TryGetValue("IsTestProject", out var testValue) && testValue.Equals("true", StringComparison.OrdinalIgnoreCase)
                || document.Descendants().Any(node => node.Name.LocalName == "PackageReference" && (node.Attribute("Include")?.Value.Contains("test", StringComparison.OrdinalIgnoreCase) == true));
            lines.Add($"Project metadata: {Path.GetRelativePath(root, projectFile)} | TargetFramework={frameworks} | TestProject={isTest}");
            foreach (var reference in document.Descendants().Where(node => node.Name.LocalName == "ProjectReference").Select(node => node.Attribute("Include")?.Value).Where(value => !string.IsNullOrWhiteSpace(value)))
                lines.Add($"  ProjectReference: {reference}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            lines.Add($"Project metadata unavailable: {Path.GetRelativePath(root, projectFile)} | {ex.Message}");
        }
        return lines;
    }
}
