using Avalonia.Controls;
using Avalonia.Threading;
using OllamaAgent.App.UI;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view over <see cref="ToolApprovalViewModel"/>: the XAML supplies the buttons, and this code-behind
/// wires the approval decisions and the cancellation registration.
/// </summary>
/// <remarks>
/// The parameterless constructor exists so the XAML compiler can generate the <c>Build</c> method for the
/// compiled bindings; the operation details are supplied through <see cref="Initialize"/>.
/// </remarks>
public sealed partial class ToolApprovalWindow : Window
{
    private readonly ToolApprovalViewModel _viewModel = new();

    public ToolApprovalWindow() => InitializeComponent();

    /// <summary>Sets the operation details and wires the decision buttons. Call before showing the window.</summary>
    public void Initialize(string toolName, string argument, CancellationToken cancellationToken)
    {
        _viewModel.ToolName = toolName;
        _viewModel.Argument = argument;
        _viewModel.ShowAlwaysAllow = AgentTools.AllowsAlwaysApproval(toolName, argument);
        _viewModel.IsGitOperation = toolName.StartsWith("git", StringComparison.OrdinalIgnoreCase) || toolName.Equals("github", StringComparison.OrdinalIgnoreCase);
        DataContext = _viewModel;
        ToolNameText.Text = UiText.Format("Strings.ToolApprovalToolName", "Инструмент запрашивает выполнение: {0}", toolName);
        PreviewText.Text = AgentTools.BuildToolPreview(toolName, argument);
        HintText.Text = _viewModel.IsGitOperation
            ? UiText.Get("Strings.ToolApprovalHintGit", "Проверьте репозиторий и изменяемые данные перед подтверждением.")
            : UiText.Get("Strings.ToolApprovalHintDefault", "Проверьте аргументы перед подтверждением.");
        AlwaysAllowButton.IsVisible = _viewModel.ShowAlwaysAllow;
        RejectButton.Click += (_, _) => { _viewModel.Reject(); Close(); };
        AllowOnceButton.Click += (_, _) => { _viewModel.AllowOnce(); Close(); };
        AlwaysAllowButton.Click += (_, _) => { _viewModel.AlwaysAllow(); Close(); };
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(Close));
    }

    /// <summary>The decision the user made.</summary>
    public ToolApprovalDecision Decision => _viewModel.Decision;
}
