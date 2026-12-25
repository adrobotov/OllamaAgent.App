using System.Windows.Input;

namespace OllamaAgent.App.UI.ViewModels;

using OllamaAgent.App.UI;

/// <summary>One row of the workflow journal list.</summary>
public sealed class WorkflowItemViewModel(WorkflowEntry entry, ICommand showCommand)
{
    /// <summary>The journal entry this row represents; passed back to <see cref="ShowCommand"/>.</summary>
    public WorkflowEntry Entry { get; } = entry;

    public string Name { get; } = entry.Name;

    public string Text { get; } = FormatText(entry);

    public ICommand ShowCommand { get; } = showCommand;

    private static string FormatText(WorkflowEntry entry)
    {
        var status = entry.Status switch
        {
            ToolExecutionStatus.Started => UiText.Get("Strings.WorkflowStatusStarted", "started"),
            ToolExecutionStatus.AwaitingApproval => UiText.Get("Strings.WorkflowStatusAwaitingApproval", "awaiting approval"),
            ToolExecutionStatus.Completed => UiText.Get("Strings.WorkflowStatusCompleted", "completed"),
            ToolExecutionStatus.Failed => UiText.Get("Strings.WorkflowStatusFailed", "failed"),
            ToolExecutionStatus.Cancelled => UiText.Get("Strings.WorkflowStatusCancelled", "cancelled"),
            _ => entry.Status.ToString()
        };
        return UiText.Format("Strings.WorkflowItemFormat", "{0} · {1}\n{2}", entry.Name, status, entry.Summary);
    }
}
