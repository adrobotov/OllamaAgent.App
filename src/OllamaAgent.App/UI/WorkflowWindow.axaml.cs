using Avalonia.Controls;
using Avalonia.Threading;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view showing the details of one workflow journal entry: the status line, the full output and a
/// close button. The content is supplied through <see cref="Initialize"/> because it is read-only data.
/// </summary>
/// <remarks>
/// The parameterless constructor exists so the XAML compiler can generate the <c>Build</c> method for the
/// compiled bindings.
/// </remarks>
public sealed partial class WorkflowWindow : Window
{
    public WorkflowWindow() => InitializeComponent();

    /// <summary>Sets the title and the entry details. Call before showing the window.</summary>
    public void Initialize(WorkflowEntry entry)
    {
        Title = $"Workflow · {entry.Name}";
        var details = entry.Details ?? entry.Summary ?? entry.Status.ToString();
        var duration = entry.FinishedAt is { } finished ? $"{(finished - entry.StartedAt).TotalSeconds:F1} с" : "выполняется";
        StatusText.Text = $"Статус: {entry.Status} · Длительность: {duration}";
        DetailsText.Text = details;
        CloseButton.Click += (_, _) => Close();
    }
}
