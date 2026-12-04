using System.Windows.Input;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>One row of the workflow journal list.</summary>
public sealed class WorkflowItemViewModel(WorkflowEntry entry, ICommand showCommand)
{
    /// <summary>The journal entry this row represents; passed back to <see cref="ShowCommand"/>.</summary>
    public WorkflowEntry Entry { get; } = entry;

    public string Name { get; } = entry.Name;

    public string Text { get; } = $"{entry.Name} · {entry.Status}\n{entry.Summary}";

    public ICommand ShowCommand { get; } = showCommand;
}
