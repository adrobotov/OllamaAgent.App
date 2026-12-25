using Avalonia.Controls;
using Avalonia.Threading;
using OllamaAgent.App.UI;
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
        Title = UiText.Format("Strings.WorkflowWindowTitle", "Workflow · {0}", entry.Name);
        var details = entry.Details ?? entry.Summary ?? entry.Status.ToString();
        var duration = entry.FinishedAt is { } finished
            ? UiText.Format("Strings.WorkflowDurationFormat", "{0:F1} с", (finished - entry.StartedAt).TotalSeconds)
            : UiText.Get("Strings.WorkflowRunning", "выполняется");
        var status = entry.Status switch
        {
            ToolExecutionStatus.Started => UiText.Get("Strings.WorkflowStatusStarted", "started"),
            ToolExecutionStatus.AwaitingApproval => UiText.Get("Strings.WorkflowStatusAwaitingApproval", "awaiting approval"),
            ToolExecutionStatus.Completed => UiText.Get("Strings.WorkflowStatusCompleted", "completed"),
            ToolExecutionStatus.Failed => UiText.Get("Strings.WorkflowStatusFailed", "failed"),
            ToolExecutionStatus.Cancelled => UiText.Get("Strings.WorkflowStatusCancelled", "cancelled"),
            _ => entry.Status.ToString()
        };
        StatusText.Text = UiText.Format("Strings.WorkflowStatusFormat", "Статус: {0} · Длительность: {1}", status, duration);
        DetailsText.Text = details;
        CloseButton.Click += (_, _) => Close();
    }
}
