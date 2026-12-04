using System.Text.Json;

namespace OllamaAgent.App;

public sealed record ProjectSettings(
    IReadOnlyList<string>? EnabledTools = null)
{
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? [];
}

public sealed record Project(
    string Id,
    string Name,
    string RootPath,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ProjectSettings? Settings = null)
{
    public override string ToString() => Name;

    public ProjectSettings Settings { get; init; } = Settings ?? new();

    public static Project Create(string name, string rootPath, ProjectSettings? settings = null)
    {
        var normalizedPath = ValidateRootPath(rootPath);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Project name is required.", nameof(name));
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid().ToString("N"), name.Trim(), normalizedPath, now, now, settings);
    }

    public Project WithRootPath(string rootPath)
        => this with { RootPath = ValidateRootPath(rootPath), UpdatedAt = DateTimeOffset.UtcNow };

    public string ConversationDirectory(string applicationDirectory)
        => Path.Combine(applicationDirectory, "projects", Id, "conversations");

    public static string ValidateRootPath(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath)) throw new ArgumentException("Project root path is required.", nameof(rootPath));
        var fullPath = Path.GetFullPath(rootPath.Trim());
        if (!Directory.Exists(fullPath)) throw new DirectoryNotFoundException(fullPath);
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>
    /// Reads the project list. A corrupt file is moved aside instead of blocking startup, so the caller
    /// gets an empty list and recreates the default project on the next save.
    /// </summary>
    public static async Task<IReadOnlyList<Project>> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return [];
        try
        {
            using var stream = File.OpenRead(path);
            var projects = await JsonSerializer.DeserializeAsync<List<Project>>(stream, Options, cancellationToken).ConfigureAwait(false) ?? [];
            return projects
                .Where(project => !string.IsNullOrWhiteSpace(project.Id) && !string.IsNullOrWhiteSpace(project.RootPath))
                .ToArray();
        }
        catch (JsonException) { Quarantine(path); return []; }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    public static async Task SaveAsync(string path, IEnumerable<Project> projects, CancellationToken cancellationToken = default)
    {
        var values = projects.ToArray();
        if (values.GroupBy(project => project.Id, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new InvalidOperationException("Project IDs must be unique.");
        var duplicatePath = values.GroupBy(project => NormalizeForComparison(project.RootPath), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicatePath is not null) throw new InvalidOperationException("Project root paths must be unique.");
        await AtomicFileStore.WriteAsync(path, values, Options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the project for <paramref name="rootPath"/>, creating it when missing. A vanished working
    /// directory falls back to the current directory so a stale setting cannot stop the application.
    /// </summary>
    public static async Task<Project> GetOrCreateDefaultAsync(string path, string rootPath, CancellationToken cancellationToken = default)
    {
        var projects = (await LoadAsync(path, cancellationToken).ConfigureAwait(false)).ToList();
        var normalizedRoot = TryNormalizeRoot(rootPath)
            ?? TryNormalizeRoot(Environment.CurrentDirectory)
            ?? Environment.CurrentDirectory;
        var existing = projects.FirstOrDefault(project => string.Equals(
            NormalizeForComparison(project.RootPath), NormalizeForComparison(normalizedRoot), StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var project = Project.Create("Default", normalizedRoot);
        projects.Add(project);
        await SaveAsync(path, projects, cancellationToken).ConfigureAwait(false);
        return project;
    }

    private static string? TryNormalizeRoot(string rootPath)
    {
        try { return Project.ValidateRootPath(rootPath); }
        catch (Exception ex) when (ex is DirectoryNotFoundException or ArgumentException or IOException) { return null; }
    }

    private static void Quarantine(string path)
    {
        try { File.Move(path, path + ".corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string NormalizeForComparison(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
