using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace OllamaAgent.App;

/// <summary>
/// Builds the small modal dialogs owned by the main window: the single-line prompt, the workflow entry
/// details and the tool/plan approval confirmations. Extracted from <c>MainWindow</c> so the window keeps
/// only navigation and bindings while the dialog composition lives in one place. Each dialog is now a
/// dedicated XAML window (<see cref="PromptWindow"/>, <see cref="WorkflowWindow"/>,
/// <see cref="ToolApprovalWindow"/>, <see cref="PlanApprovalWindow"/>).
/// </summary>
internal static class DialogWindows
{
    public static async Task<string?> PromptAsync(Window owner, string title, string initial)
    {
        var window = new PromptWindow();
        window.Initialize(title, initial);
        await window.ShowDialog(owner);
        return window.Result;
    }

    public static async Task ShowWorkflowAsync(Window owner, WorkflowEntry entry)
    {
        var window = new WorkflowWindow();
        window.Initialize(entry);
        await window.ShowDialog(owner);
    }

    public static async Task<ToolApprovalDecision> ConfirmToolAsync(Window owner, string toolName, string argument, CancellationToken cancellationToken)
    {
        var window = new ToolApprovalWindow();
        window.Initialize(toolName, argument, cancellationToken);
        await window.ShowDialog(owner);
        return window.Decision;
    }

    public static async Task<bool> ConfirmPlanAsync(Window owner, AgentPlan plan, CancellationToken cancellationToken)
    {
        var window = new PlanApprovalWindow();
        window.Initialize(plan, cancellationToken);
        return await window.ShowDialog<bool>(owner);
    }
}
