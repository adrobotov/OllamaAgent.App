namespace OllamaAgent.App;

/// <summary>Where a skill was found, in priority order: a project skill overrides a global one with the same name.</summary>
public enum SkillSource
{
    Global,
    Project
}

/// <summary>
/// One skill as defined by the Agent Skills specification: a directory with a <c>SKILL.md</c> whose YAML
/// frontmatter carries <c>name</c> and <c>description</c> and whose body holds the instructions.
/// </summary>
/// <param name="Name">Identifier from the frontmatter, already validated against the specification.</param>
/// <param name="Description">Short summary that goes into the system prompt index.</param>
/// <param name="Directory">Absolute directory that holds the skill; resource reads stay inside it.</param>
/// <param name="Body">Markdown body of <c>SKILL.md</c>, loaded lazily by the skill tool, not with the index.</param>
/// <param name="Source">Whether the skill came from the user's directory or from the project.</param>
/// <param name="AllowedTools">Tool names from the frontmatter; a non-empty list restricts the run via <see cref="SkillToolRestriction"/>.</param>
public sealed record Skill(
    string Name,
    string Description,
    string Directory,
    string Body,
    SkillSource Source,
    IReadOnlyList<string> AllowedTools)
{
    /// <summary>The <c>SKILL.md</c> file this skill was read from.</summary>
    public string FilePath => Path.Combine(Directory, SkillCatalog.SkillFileName);

    /// <summary>True when the skill directory is inside <paramref name="directory"/>.</summary>
    public bool IsInside(string directory)
        => Directory.StartsWith(directory, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A skill directory that could not be used, with the reason shown in the UI.</summary>
public sealed record SkillError(string Path, string Message);
