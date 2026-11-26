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

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent", "projects.json");

    public static async Task<IReadOnlyList<Project>> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        var projects = await JsonSerializer.DeserializeAsync<List<Project>>(stream, Options, cancellationToken).ConfigureAwait(false) ?? [];
        return projects.Where(project => !string.IsNullOrWhiteSpace(project.Id)).ToArray();
    }

    public static async Task SaveAsync(string path, IEnumerable<Project> projects, CancellationToken cancellationToken = default)
    {
        var values = projects.ToArray();
        if (values.GroupBy(project => project.Id, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new InvalidOperationException("Project IDs must be unique.");
        var duplicatePath = values.GroupBy(project => NormalizeForComparison(project.RootPath), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicatePath is not null) throw new InvalidOperationException("Project root paths must be unique.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, values, Options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally { File.Delete(temporaryPath); }
    }

    public static async Task<Project> GetOrCreateDefaultAsync(string path, string rootPath, CancellationToken cancellationToken = default)
    {
        var projects = (await LoadAsync(path, cancellationToken).ConfigureAwait(false)).ToList();
        var normalizedRoot = Project.ValidateRootPath(rootPath);
        var existing = projects.FirstOrDefault(project => string.Equals(
            NormalizeForComparison(project.RootPath), NormalizeForComparison(normalizedRoot), StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var project = Project.Create("Default", normalizedRoot);
        projects.Add(project);
        await SaveAsync(path, projects, cancellationToken).ConfigureAwait(false);
        return project;
    }

    private static string NormalizeForComparison(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
