using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The skill tool is the only way a skill body reaches the model, so the path it reads is checked against the
/// skill's own directory and the result is checked to stay bounded.
/// </summary>
public sealed class SkillToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ollama-agent-skill-tools-" + Guid.NewGuid().ToString("N"));
    private readonly SkillCatalogProvider _provider = new();

    public SkillToolsTests()
    {
        Directory.CreateDirectory(_root);
        WriteSkill("pdf", "Work with PDF files.", body: "# Steps\nDo the thing.");
        Directory.CreateDirectory(Path.Combine(_root, "pdf", "references"));
        File.WriteAllText(Path.Combine(_root, "pdf", "references", "checklist.md"), "1. Check\n2. Verify");
        File.WriteAllText(Path.Combine(_root, "outside.txt"), "secret");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Definitions_UseTheExternalNameSoTheApprovalDialogNamesTheOwner()
    {
        var tool = new SkillTools(() => _provider.Current);

        var definition = Assert.Single(tool.Definitions);
        Assert.Equal("skills__skill", definition.Function.Name);
        Assert.Equal("skills", tool.Name);
        Assert.Equal(["name"], definition.Function.Parameters.Required);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsTheSkillBodyLabelledAsUntrusted()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf"}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.StartsWith("[Untrusted external content]", result.Output);
        Assert.Contains("# Steps", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_ListsWhatIsAvailableWhenTheNameIsUnknown()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"absent"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("pdf", result.Output);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task ExecuteAsync_RequiresAName(string argument)
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", argument, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("A skill name is required.", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotServeADisabledSkill()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)], ["pdf"]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("none", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_ReadsAResourceInsideTheSkillDirectory()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf","path":"references/checklist.md"}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("1. Check", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_RefusesAPathThatEscapesTheSkillDirectory()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf","path":"../../outside.txt"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.DoesNotContain("secret", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_ReportsAMissingResource()
    {
        var tool = new SkillTools(() => _provider.Current);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf","path":"references/absent.md"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Resource not found", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_TurnsOnTheRestrictionWhenTheSkillDeclaresAllowedTools()
    {
        WriteSkill("strict", "Only two tools.", allowedTools: ["read_file", "srv__echo"]);
        var restriction = new SkillToolRestriction();
        var tool = new SkillTools(() => _provider.Current, restriction);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"strict"}""", CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(restriction.IsActive);
        Assert.Equal(["read_file", "srv__echo"], restriction.Active);
        Assert.Contains("restricts this run to", result.Output);
    }

    [Fact]
    public async Task ExecuteAsync_LeavesTheRestrictionOffWhenTheSkillDeclaresNone()
    {
        var restriction = new SkillToolRestriction();
        var tool = new SkillTools(() => _provider.Current, restriction);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        await tool.ExecuteAsync("skills__skill", """{"name":"pdf"}""", CancellationToken.None);

        Assert.False(restriction.IsActive);
        Assert.Null(restriction.Active);
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotTurnOnTheRestrictionForAFailedRead()
    {
        WriteSkill("strict", "Only two tools.", allowedTools: ["read_file"]);
        var restriction = new SkillToolRestriction();
        var tool = new SkillTools(() => _provider.Current, restriction);
        _provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var result = await tool.ExecuteAsync("skills__skill", """{"name":"pdf","path":"../../outside.txt"}""", CancellationToken.None);

        Assert.False(result.Success);
        Assert.False(restriction.IsActive);
    }

    private void WriteSkill(string name, string description, string? body = null, IReadOnlyList<string>? allowedTools = null)
    {
        var directory = Path.Combine(_root, name);
        Directory.CreateDirectory(directory);
        var frontmatter = allowedTools is null
            ? $"---\nname: {name}\ndescription: {description}\n---"
            : $"---\nname: {name}\ndescription: {description}\nallowed-tools:\n{string.Join("\n", allowedTools.Select(tool => $"  - {tool}"))}\n---";
        File.WriteAllText(Path.Combine(directory, "SKILL.md"),
            $"{frontmatter}\n{body ?? string.Empty}");
    }
}
