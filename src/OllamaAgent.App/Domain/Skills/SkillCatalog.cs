using System.Text.RegularExpressions;

namespace OllamaAgent.App;

/// <summary>A directory to scan for skills and the source it represents.</summary>
public sealed record SkillRoot(string Directory, SkillSource Source);

/// <summary>
/// The skills discovered on disk. Only the frontmatter is read at load time: the body of a <c>SKILL.md</c>
/// stays on disk until the model asks for that skill, which is what keeps a large catalog out of the prompt.
/// </summary>
public sealed partial class SkillCatalog
{
    public const string SkillFileName = "SKILL.md";
    public const int MaxSkills = 100;
    public const int MaxSkillFileBytes = 512 * 1024;
    public const int MaxNameLength = 64;
    public const int MaxDescriptionLength = 1024;
    private const int MaxScanDepth = 4;

    private static readonly string[] SkippedDirectories = [".git", "node_modules", "bin", "obj", ".vs", ".idea"];

    private readonly Dictionary<string, Skill> _byName;
    private readonly HashSet<string> _disabled;

    private SkillCatalog(Dictionary<string, Skill> byName, IReadOnlyList<SkillError> errors, HashSet<string> disabled)
    {
        _byName = byName;
        Errors = errors;
        _disabled = disabled;
    }

    /// <summary>Every skill found, including disabled ones, in discovery order.</summary>
    public IReadOnlyList<Skill> Skills => [.. _byName.Values];

    /// <summary>Skill directories that were rejected, with the reason.</summary>
    public IReadOnlyList<SkillError> Errors { get; }

    /// <summary>Skills whose name is not in the disabled set.</summary>
    public IReadOnlyList<Skill> Enabled => [.. _byName.Values.Where(skill => !_disabled.Contains(skill.Name))];

    /// <summary>Names the user switched off.</summary>
    public IReadOnlyList<string> Disabled => [.. _disabled];

    /// <summary>An empty catalog, used before the first scan and in tests.</summary>
    public static SkillCatalog Empty { get; } = new(new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase), [], new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// Scans the roots in priority order: the first root that provides a name wins, so a project skill
    /// overrides a global one with the same name. Unreadable or invalid skills are reported, not thrown.
    /// </summary>
    public static SkillCatalog Load(IEnumerable<SkillRoot> roots, IEnumerable<string>? disabled = null)
    {
        var byName = new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<SkillError>();
        var disabledSet = new HashSet<string>(disabled ?? [], StringComparer.Ordinal);

        foreach (var root in roots)
        {
            if (!System.IO.Directory.Exists(root.Directory)) continue;
            foreach (var directory in EnumerateSkillDirectories(root.Directory, errors))
            {
                if (byName.Count >= MaxSkills)
                {
                    errors.Add(new SkillError(directory, $"Only the first {MaxSkills} skills are loaded."));
                    break;
                }

                LoadOne(directory, root.Source, byName, errors);
            }
        }

        return new SkillCatalog(byName, errors, disabledSet);
    }

    /// <summary>Returns a copy with the given names switched off.</summary>
    public SkillCatalog WithDisabled(IEnumerable<string> disabled)
        => new(_byName, Errors, new HashSet<string>(disabled, StringComparer.Ordinal));

    /// <summary>Looks a skill up by name, ignoring case.</summary>
    public Skill? Find(string? name)
        => name is not null && _byName.TryGetValue(name.Trim(), out var skill) ? skill : null;

    /// <summary>Checks a frontmatter pair against the specification; null means valid.</summary>
    public static string? Validate(string? name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Skill name is required.";
        if (name.Length > MaxNameLength) return $"Skill name must be at most {MaxNameLength} characters.";
        if (!SkillNamePattern().IsMatch(name))
            return "Skill name must use lowercase letters, digits and single hyphens.";
        if (string.IsNullOrWhiteSpace(description)) return "Skill description is required.";
        if (description.Length > MaxDescriptionLength)
            return $"Skill description must be at most {MaxDescriptionLength} characters.";
        return null;
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SkillNamePattern();

    private static IEnumerable<string> EnumerateSkillDirectories(string root, List<SkillError> errors)
    {
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            var (path, depth) = pending.Dequeue();
            string[] children;
            try
            {
                children = System.IO.Directory.GetDirectories(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                errors.Add(new SkillError(path, exception.Message));
                continue;
            }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (SkippedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (File.Exists(Path.Combine(child, SkillFileName))) yield return child;
                if (depth + 1 < MaxScanDepth) pending.Enqueue((child, depth + 1));
            }
        }
    }

    private static void LoadOne(string directory, SkillSource source, Dictionary<string, Skill> byName, List<SkillError> errors)
    {
        var file = Path.Combine(directory, SkillFileName);
        string text;
        try
        {
            var info = new FileInfo(file);
            if (info.Length > MaxSkillFileBytes)
            {
                errors.Add(new SkillError(file, $"SKILL.md must be at most {MaxSkillFileBytes} bytes."));
                return;
            }

            text = File.ReadAllText(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Add(new SkillError(file, exception.Message));
            return;
        }

        if (!SkillFrontmatter.TryParse(text, out var frontmatter))
        {
            errors.Add(new SkillError(file, "SKILL.md must start with a YAML frontmatter block closed by ---."));
            return;
        }

        var name = frontmatter.Value("name");
        var description = frontmatter.Value("description");
        var error = Validate(name, description);
        if (error is not null)
        {
            errors.Add(new SkillError(file, error));
            return;
        }

        name = name!.Trim();
        if (byName.ContainsKey(name))
        {
            errors.Add(new SkillError(file, $"Skill '{name}' is already provided by a higher priority directory."));
            return;
        }

        var allowedTools = frontmatter.List("allowed-tools");
        byName[name] = new Skill(name, description!.Trim(), directory, frontmatter.Body, source, allowedTools);
    }
}
