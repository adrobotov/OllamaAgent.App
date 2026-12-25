using Avalonia.Controls;
using OllamaAgent.App.UI;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view over <see cref="ProjectViewModel"/>: the XAML binds to the view model, and this code-behind
/// only wires the folder picker and the create button.
/// </summary>
public sealed partial class ProjectWindow : Window
{
    private readonly ProjectViewModel _viewModel = new();

    public ProjectWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        BrowseButton.Click += async (_, _) =>
        {
            var title = UiText.Get("Strings.ProjectBrowseFolder", "Выберите рабочую папку");
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false });
            if (folders.Count > 0) _viewModel.Path = folders[0].Path.LocalPath;
        };
        CreateButton.Click += (_, _) =>
        {
            _viewModel.Create();
            if (_viewModel.Project is not null) Close(true);
        };
    }

    /// <summary>The created project, or null when the dialog was cancelled.</summary>
    public Project? Result => _viewModel.Project;
}
