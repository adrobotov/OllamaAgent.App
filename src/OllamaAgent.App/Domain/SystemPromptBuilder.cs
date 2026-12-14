using System.Text;

namespace OllamaAgent.App;

/// <summary>
/// Builds the instruction block that lists the skills available to the model.
/// </summary>
/// <remarks>
/// Only the index travels in the prompt: name and one-line description per skill, capped at
/// <see cref="MaxIndexEntries"/>. The body of a <c>SKILL.md</c> is deliberately absent, because a catalog of
/// a dozen skills would otherwise push the conversation out of the context window before the model reads a
/// single user message. The body arrives through the skill tool when the model picks a skill.
/// </remarks>
public sealed class SystemPromptBuilder : ISystemPromptBuilder
{
    /// <summary>How many skills are listed before the rest are counted.</summary>
    public const int MaxIndexEntries = 40;

    private readonly Func<SkillCatalog> _skills;

    public SystemPromptBuilder(Func<SkillCatalog> skills) => _skills = skills;

    /// <inheritdoc />
    public string Build()
    {
        var catalog = _skills();
        var enabled = catalog?.Enabled ?? [];
        if (enabled.Count == 0) return string.Empty;

        var listed = enabled.Take(MaxIndexEntries).ToArray();
        var builder = new StringBuilder();
        builder.AppendLine("Skills available for this task:");
        foreach (var skill in listed)
            builder.AppendLine($"- {skill.Name}: {OneLine(skill.Description)}");

        var hidden = enabled.Count - listed.Length;
        if (hidden > 0) builder.AppendLine($"- ... and {hidden} more.");
        builder.AppendLine("When a task matches a skill, call the skill tool with that name before answering.");
        return builder.ToString();
    }

    /// <summary>A frontmatter description may span lines; the index keeps one skill per line.</summary>
    private static string OneLine(string description)
        => string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
}
