using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// State of the tool approval confirmation dialog: the operation being proposed and the decision.
/// </summary>
public sealed partial class ToolApprovalViewModel : ObservableObject
{
    [ObservableProperty] private string _toolName = "";
    [ObservableProperty] private string _argument = "";
    [ObservableProperty] private bool _showAlwaysAllow = true;
    [ObservableProperty] private bool _isGitOperation;

    /// <summary>The decision signalled when the dialog closes.</summary>
    public ToolApprovalDecision Decision { get; private set; } = ToolApprovalDecision.Reject;

    public void AllowOnce() => Decision = ToolApprovalDecision.AllowOnce;

    public void AlwaysAllow() => Decision = ToolApprovalDecision.AlwaysAllow;

    public void Reject() => Decision = ToolApprovalDecision.Reject;
}
