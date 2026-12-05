using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// State of the new-project dialog: the name and folder being entered and the creation result.
/// </summary>
/// <remarks>
/// Free of Avalonia types on purpose; the view binds to these properties and calls <see cref="Create"/>.
/// </remarks>
public sealed partial class ProjectViewModel : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _path = "";
    [ObservableProperty] private string _status = "";

    /// <summary>Creates the project from the entered values; reports problems through <see cref="Status"/>.</summary>
    public void Create()
    {
        try
        {
            Project = Project.Create(Name ?? "", Path ?? "");
            Status = string.Empty;
        }
        catch (Exception ex)
        {
            Project = null;
            Status = ex.Message;
        }
    }

    /// <summary>The created project, or null while the dialog has not been validated.</summary>
    public Project? Project { get; private set; }
}
