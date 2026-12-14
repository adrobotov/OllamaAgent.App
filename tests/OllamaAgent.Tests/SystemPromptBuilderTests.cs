using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The prompt block is sent with every request, so it is checked to stay small and to name skills without
/// carrying their bodies.
/// </summary>
public sealed class SystemPromptBuilderTests
{
    [Fact]
    public void Build_IsEmptyWithoutSkills()
    {
        var builder = new SystemPromptBuilder(() => SkillCatalog.Empty);

        Assert.Equal(string.Empty, builder.Build());
    }

    [Fact]
    public void Build_ListsEveryEnabledSkillOnce()
    {
        var catalog = Catalog(("pdf", "Work with PDF files."), ("xlsx", "Work with spreadsheets."));

        var prompt = new SystemPromptBuilder(() => catalog).Build();

        Assert.Contains("- pdf: Work with PDF files.", prompt);
        Assert.Contains("- xlsx: Work with spreadsheets.", prompt);
        Assert.DoesNotContain("more.", prompt);
    }

    [Fact]
    public void Build_CapsTheIndexAndCountsTheRest()
    {
        var skills = Enumerable.Range(0, SystemPromptBuilder.MaxIndexEntries + 5)
            .Select(index => ("skill" + index, "Description " + index))
            .ToArray();

        var prompt = new SystemPromptBuilder(() => Catalog(skills)).Build();

        var listed = prompt.Split('\n').Count(line => line.StartsWith("- skill", StringComparison.Ordinal));
        Assert.Equal(SystemPromptBuilder.MaxIndexEntries, listed);
        Assert.Contains("and 5 more.", prompt);
    }

    [Fact]
    public void Build_KeepsOneSkillPerLineWhenTheDescriptionSpansLines()
    {
        var catalog = Catalog(("pdf", "First line\nsecond line"));

        var prompt = new SystemPromptBuilder(() => catalog).Build();

        Assert.Contains("- pdf: First line second line", prompt);
    }

    [Fact]
    public void Build_TellsTheModelHowToReadASkill()
    {
        var prompt = new SystemPromptBuilder(() => Catalog(("pdf", "d"))).Build();

        Assert.Contains("call the skill tool", prompt);
    }

    private static SkillCatalog Catalog(params (string Name, string Description)[] skills)
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-prompt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var (name, description) in skills)
            {
                var directory = Path.Combine(root, name);
                Directory.CreateDirectory(directory);
                var block = description.Contains('\n')
                    ? $"> \n  {description.Replace("\n", "\n  ")}"
                    : description;
                File.WriteAllText(Path.Combine(directory, "SKILL.md"), $"---\nname: {name}\ndescription: {block}\n---\nbody");
            }

            return SkillCatalog.Load([new SkillRoot(root, SkillSource.Project)]);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
