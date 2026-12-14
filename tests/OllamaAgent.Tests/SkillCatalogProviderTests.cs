using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

/// <summary>
/// The skills list is a projection of the catalog, so both the projection and the provider that feeds it are
/// checked here: what the sidebar shows and what the next request actually sees.
/// </summary>
public sealed class SkillCatalogProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ollama-agent-provider-" + Guid.NewGuid().ToString("N"));

    public SkillCatalogProviderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Refresh_PublishesTheCatalogAndRaisesChanged()
    {
        WriteSkill("pdf", "Work with PDF files.");
        var provider = new SkillCatalogProvider();
        var raised = 0;
        provider.Changed += (_, _) => raised++;

        var catalog = provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        Assert.Equal(1, raised);
        Assert.Same(catalog, provider.Current);
        Assert.Single(catalog.Enabled);
    }

    [Fact]
    public void Disable_TakesEffectWithoutRescanning()
    {
        WriteSkill("pdf", "Work with PDF files.");
        var provider = new SkillCatalogProvider();
        provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        provider.Disable(["pdf"]);

        Assert.Empty(provider.Current.Enabled);
        Assert.Single(provider.Current.Skills);
        Assert.Equal(["pdf"], provider.Current.Disabled);
    }

    [Fact]
    public void Refresh_WithAMissingRootYieldsAnEmptyCatalog()
    {
        WriteSkill("pdf", "Work with PDF files.");
        var provider = new SkillCatalogProvider();
        provider.Refresh([new SkillRoot(_root, SkillSource.Project)]);

        var catalog = provider.Refresh([new SkillRoot(Path.Combine(_root, "absent"), SkillSource.Global)]);

        Assert.Empty(catalog.Skills);
        Assert.Empty(catalog.Errors);
        Assert.Same(catalog, provider.Current);
    }

    [Fact]
    public void SkillOptionViewModel_ShowsNameSourceAndDescription()
    {
        WriteSkill("pdf", "Work with PDF files.");
        var skill = Assert.Single(SkillCatalog.Load([new SkillRoot(_root, SkillSource.Project)]).Skills);

        var item = new SkillOptionViewModel(skill);

        Assert.Equal("pdf", item.Name);
        Assert.Equal("Work with PDF files.", item.Description);
        Assert.Contains("проект", item.Source);
        Assert.Contains("pdf (", item.DisplayName);
        Assert.True(item.IsEnabled);
    }

    [Fact]
    public void SkillOptionViewModel_RaisesPropertyChangedWhenSwitchedOff()
    {
        WriteSkill("pdf", "Work with PDF files.");
        var skill = Assert.Single(SkillCatalog.Load([new SkillRoot(_root, SkillSource.Project)]).Skills);
        var item = new SkillOptionViewModel(skill);
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.IsEnabled = false;

        Assert.False(item.IsEnabled);
        Assert.Contains(nameof(SkillOptionViewModel.IsEnabled), changed);
    }

    private void WriteSkill(string name, string description)
    {
        var directory = Path.Combine(_root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "SKILL.md"), $"---\nname: {name}\ndescription: {description}\n---\nbody");
    }
}
