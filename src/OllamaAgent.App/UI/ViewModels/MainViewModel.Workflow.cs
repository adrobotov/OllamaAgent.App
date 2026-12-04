using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    private void WireAgentEvents()
    {
        var agent = _agent;
        if (agent.Journal is { } journal)
        {
            journal.EntryAdded += (_, _) => _ui.Post(() =>
            {
                if (ReferenceEquals(_agent, agent)) UpdateWorkflowList(journal.Entries);
            });
            UpdateWorkflowList(journal.Entries);
        }
    }

    private void UpdateWorkflowList(IReadOnlyList<WorkflowEntry> entries)
    {
        Workflow.Clear();
        foreach (var entry in entries.TakeLast(12).Reverse())
            Workflow.Add(new WorkflowItemViewModel(entry, ShowWorkflowCommand));
    }

    [RelayCommand]
    private Task ShowWorkflowAsync(WorkflowEntry entry) => _ui.ShowWorkflowAsync(entry);
}
