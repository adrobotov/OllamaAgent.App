using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// Skill loading decides what the model can discover and what it can read, so both the frontmatter subset and
/// the directory scan are checked against literal files on disk.
/// </summary>
public sealed class SkillCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ollama-agent-skills-" + Guid.NewGuid().ToString("N"));

    public SkillCatalogTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Frontmatter_ParsesScalarsAndBody()
    {
        var parsed = SkillFrontmatter.TryParse("---\nname: pdf-tools\ndescription: Work with PDF files.\n---\n# Heading\n\nBody.", out var frontmatter);

        Assert.True(parsed);
        Assert.Equal("pdf-tools", frontmatter.Value("name"));
        Assert.Equal("Work with PDF files.", frontmatter.Value("description"));
        Assert.Equal("# Heading\n\nBody.", frontmatter.Body);
    }

    [Fact]
    public void Frontmatter_ParsesBlockScalarsAndLists()
    {
        const string text = "---\nname: pdf\ndescription: >\n  One line\n  joined.\nallowed-tools:\n  - read_file\n  - write_file\n---\nbody";
        Assert.True(SkillFrontmatter.TryParse(text, out var frontmatter));

        Assert.Equal("One line joined.", frontmatter.Value("description"));
        Assert.Equal(["read_file", "write_file"], frontmatter.List("allowed-tools"));
    }

    [Fact]
    public void Frontmatter_ParsesLiteralBlocksAndStripsQuotes()
    {
        const string text = "---\nname: \"pdf\"\ndescription: |\n  first\n  second\n---\n";
        Assert.True(SkillFrontmatter.TryParse(text, out var frontmatter));

        Assert.Equal("pdf", frontmatter.Value("name"));
        Assert.Equal("first\nsecond", frontmatter.Value("description"));
    }

    [Theory]
    [InlineData("no frontmatter")]
    [InlineData("---\nname: pdf\nbody without a closing delimiter")]
    [InlineData("")]
    public void Frontmatter_RejectsDocumentsWithoutACompleteBlock(string text)
    {
        Assert.False(SkillFrontmatter.TryParse(text, out _));
    }

    [Theory]
    [InlineData("pdf-tools", "Work with PDF files.", null)]
    [InlineData("a1", "d", null)]
    [InlineData("PDF", "d", "Skill name must use lowercase letters, digits and single hyphens.")]
    [InlineData("pdf_tools", "d", "Skill name must use lowercase letters, digits and single hyphens.")]
    [InlineData("-pdf", "d", "Skill name must use lowercase letters, digits and single hyphens.")]
    [InlineData("pdf--tools", "d", "Skill name must use lowercase letters, digits and single hyphens.")]
    [InlineData("", "d", "Skill name is required.")]
    [InlineData("pdf", "", "Skill description is required.")]
    public void Validate_FollowsTheSpecification(string name, string description, string? expected)
        => Assert.Equal(expected, SkillCatalog.Validate(name, description));

    [Fact]
    public void Validate_RejectsAnOversizedNameOrDescription()
    {
        Assert.NotNull(SkillCatalog.Validate(new string('a', 65), "d"));
        Assert.NotNull(SkillCatalog.Validate("pdf", new string('d', 1025)));
    }

    [Fact]
    public void Load_FindsNestedSkillsAndSkipsIgnoredDirectories()
    {
        WriteSkill("alpha", "First skill.");
        WriteSkill("group/beta", "Second skill.", skillName: "beta");
        Directory.CreateDirectory(Path.Combine(_root, "node_modules", "gamma"));
        File.WriteAllText(Path.Combine(_root, "node_modules", "gamma", "SKILL.md"), "---\nname: gamma\ndescription: d\n---\n");

        var catalog = SkillCatalog.Load([new SkillRoot(_root, SkillSource.Global)]);

        Assert.Equal(["alpha", "beta"], catalog.Skills.Select(skill => skill.Name).Order());
        Assert.Empty(catalog.Errors);
    }

    [Fact]
    public void Load_ProjectSkillWinsOverAGlobalOneWithTheSameName()
    {
        var global = Path.Combine(_root, "global");
        var project = Path.Combine(_root, "project");
        WriteSkill("pdf", "Global.", global);
        WriteSkill("pdf", "Project.", project);

        var catalog = SkillCatalog.Load(
            [new SkillRoot(project, SkillSource.Project), new SkillRoot(global, SkillSource.Global)]);

        var skill = Assert.Single(catalog.Skills);
        Assert.Equal("Project.", skill.Description);
        Assert.Equal(SkillSource.Project, skill.Source);
        Assert.Single(catalog.Errors);
    }

    [Fact]
    public void Load_ReportsInvalidAndUnreadableSkillsWithoutThrowing()
    {
        WriteSkill("good", "Fine.");
        Directory.CreateDirectory(Path.Combine(_root, "broken"));
        File.WriteAllText(Path.Combine(_root, "broken", "SKILL.md"), "not a skill");
        Directory.CreateDirectory(Path.Combine(_root, "bad-name"));
        File.WriteAllText(Path.Combine(_root, "bad-name", "SKILL.md"), "---\nname: Bad Name\ndescription: d\n---\n");

        var catalog = SkillCatalog.Load([new SkillRoot(_root, SkillSource.Global)]);

        Assert.Single(catalog.Skills);
        Assert.Equal(2, catalog.Errors.Count);
    }

    [Fact]
    public void Load_RejectsAFileAboveTheSizeLimit()
    {
        WriteSkill("huge", "Fine.");
        var file = Path.Combine(_root, "huge", "SKILL.md");
        File.WriteAllText(file, "---\nname: huge\ndescription: d\n---\n" + new string('x', SkillCatalog.MaxSkillFileBytes));

        var catalog = SkillCatalog.Load([new SkillRoot(_root, SkillSource.Global)]);

        Assert.Empty(catalog.Skills);
        Assert.Single(catalog.Errors);
    }

    [Fact]
    public void Load_MissingRootIsNotAnError()
        => Assert.Empty(SkillCatalog.Load([new SkillRoot(Path.Combine(_root, "absent"), SkillSource.Global)]).Errors);

    [Fact]
    public void WithDisabled_HidesTheSkillFromEnabledButKeepsItFindable()
    {
        WriteSkill("pdf", "Work with PDF files.");

        var catalog = SkillCatalog.Load([new SkillRoot(_root, SkillSource.Global)]).WithDisabled(["pdf"]);

        Assert.Empty(catalog.Enabled);
        Assert.Single(catalog.Skills);
        Assert.Equal("pdf", catalog.Find("PDF")!.Name);
        Assert.Null(catalog.Find("absent"));
    }

    [Fact]
    public void BodyIsKeptForTheSkillToolButNotForTheIndex()
    {
        WriteSkill("pdf", "Work with PDF files.", body: "# Steps\nDo the thing.");

        var skill = Assert.Single(SkillCatalog.Load([new SkillRoot(_root, SkillSource.Global)]).Skills);

        Assert.Equal("# Steps\nDo the thing.", skill.Body);
        Assert.Equal(Path.Combine(_root, "pdf", "SKILL.md"), skill.FilePath);
    }

    private void WriteSkill(string name, string description, string? root = null, string? body = null, string? skillName = null)
    {
        var directory = Path.Combine(root ?? _root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "SKILL.md"),
            $"---\nname: {skillName ?? name}\ndescription: {description}\n---\n{body ?? string.Empty}");
    }
}
