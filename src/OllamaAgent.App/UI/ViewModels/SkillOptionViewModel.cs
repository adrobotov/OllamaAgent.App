using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

using OllamaAgent.App.UI;

/// <summary>
/// One skill in the skills list: what it is, where it came from and whether the model may read it.
/// </summary>
/// <remarks>
/// Switching a skill off does not delete anything: it removes the skill from the prompt index and from the
/// skill tool, so the user can keep a skill on disk and still not pay for it in every request.
/// </remarks>
public sealed class SkillOptionViewModel : ObservableObject
{
    private bool _isEnabled = true;

    public SkillOptionViewModel(Skill skill)
    {
        Name = skill.Name;
        Description = skill.Description;
        FilePath = skill.FilePath;
        Source = skill.Source == SkillSource.Project
            ? UiText.Get("Strings.SkillSourceProject", "проект")
            : UiText.Get("Strings.SkillSourceGlobal", "глобально");
    }

    /// <summary>Identifier used by the skill tool and by the prompt index.</summary>
    public string Name { get; }

    /// <summary>One-line description shown next to the name.</summary>
    public string Description { get; }

    /// <summary>Absolute path of the <c>SKILL.md</c> the skill was read from.</summary>
    public string FilePath { get; }

    /// <summary>Whether the skill came from the project directory or from the application directory.</summary>
    public string Source { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    /// <summary>Text shown in the list: the name, the source and the description.</summary>
    public string DisplayName => $"{Name} ({Source}) — {Description}";
}
