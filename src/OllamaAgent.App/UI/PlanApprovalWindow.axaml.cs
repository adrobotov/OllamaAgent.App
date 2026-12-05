using Avalonia.Controls;
using Avalonia.Threading;

namespace OllamaAgent.App;

/// <summary>
/// Thin view confirming the agent execution plan: the plan summary and the allow/reject buttons.
/// </summary>
/// <remarks>
/// The parameterless constructor exists so the XAML compiler can generate the <c>Build</c> method for the
/// compiled bindings; the plan is supplied through <see cref="Initialize"/>.
/// </remarks>
public sealed partial class PlanApprovalWindow : Window
{
    public PlanApprovalWindow() => InitializeComponent();

    /// <summary>Sets the plan summary and wires the decision buttons. Call before showing the window.</summary>
    public void Initialize(AgentPlan plan, CancellationToken cancellationToken)
    {
        PlanText.Text = plan.Summary;
        RejectButton.Click += (_, _) => Close(false);
        AllowButton.Click += (_, _) => Close(true);
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => Close(false)));
    }
}
