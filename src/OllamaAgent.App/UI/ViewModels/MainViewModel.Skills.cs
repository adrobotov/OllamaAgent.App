using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// The skills part of the main view model: the list shown in the sidebar, the refresh command and the
/// on/off switches.
/// </summary>
/// <remarks>
/// The list is a projection of <see cref="SkillCatalog"/>. Switching a skill off does not rescan the disk: it
/// only rewrites the disabled set, so the next request stops listing that skill and the skill tool refuses it.
/// </remarks>
public sealed partial class MainViewModel
{
    /// <summary>Every skill found, including the ones switched off.</summary>
    public ObservableCollection<SkillOptionViewModel> Skills { get; } = [];

    /// <summary>Directories that were rejected, with the reason.</summary>
    public ObservableCollection<SkillError> SkillErrors { get; } = [];

    /// <summary>Rescans the skill directories of the current project.</summary>
    [RelayCommand]
    private void RefreshSkills() => LoadSkills();

    /// <summary>
    /// Loads the catalog for the current project and republishes the list. Called on initialization, before
    /// the runtime is created, so the first request already sees the skills.
    /// </summary>
    private void LoadSkills()
    {
        if (_skills is null || _project is null) return;
        try
        {
            _skills.Refresh(SkillRoots(), DisabledSkillNames());
            _logger.Info($"Skills loaded: {_skills.Current.Enabled.Count}", "skills");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.Warning($"Skill scan failed: {exception.Message}", "skills");
        }

        PublishSkills();
    }

    /// <summary>
    /// The project directory is scanned first so its skills override the global ones with the same name.
    /// </summary>
    private SkillRoot[] SkillRoots() =>
    [
        new SkillRoot(AppPaths.ProjectSkillsDirectory(_project), SkillSource.Project),
        new SkillRoot(AppPaths.SkillsDirectory, SkillSource.Global)
    ];

    private IEnumerable<string> DisabledSkillNames() => Skills.Where(item => !item.IsEnabled).Select(item => item.Name);

    private void PublishSkills()
    {
        foreach (var item in Skills) item.PropertyChanged -= OnSkillChanged;
        Skills.Clear();
        SkillErrors.Clear();

        var catalog = _skills?.Current;
        if (catalog is null) return;

        foreach (var skill in catalog.Skills)
        {
            var item = new SkillOptionViewModel(skill) { IsEnabled = !catalog.Disabled.Contains(skill.Name) };
            item.PropertyChanged += OnSkillChanged;
            Skills.Add(item);
        }

        foreach (var error in catalog.Errors) SkillErrors.Add(error);
    }

    private void OnSkillChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SkillOptionViewModel.IsEnabled) || _skills is null) return;
        _skills.Disable(DisabledSkillNames());
    }
}
