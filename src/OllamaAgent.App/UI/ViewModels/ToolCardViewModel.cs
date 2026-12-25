using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

using OllamaAgent.App.UI;

/// <summary>
/// A single tool execution card. The instance is created when the call starts and updated in place as the
/// execution moves through its lifecycle, mirroring the previous imperative card.
/// </summary>
public sealed class ToolCardViewModel : ObservableObject
{
    private string _statusText = "";
    private string _output = "";
    private bool _isCompleted;
    private bool _isFailed;
    private bool _isCancelled;
    private bool _canRetry;
    private bool _canCancel;

    public ToolCardViewModel(ToolExecutionEvent execution, ICommand retryCommand, ICommand cancelCommand)
    {
        CallId = execution.CallId;
        Name = execution.Name;
        Arguments = execution.Arguments;
        RetryCommand = retryCommand;
        CancelCommand = cancelCommand;
        Apply(execution);
    }

    public string CallId { get; }

    public string Name { get; }

    public string Arguments { get; }

    public ICommand RetryCommand { get; }

    public ICommand CancelCommand { get; }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string Output
    {
        get => _output;
        private set => SetProperty(ref _output, value);
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        private set => SetProperty(ref _isCompleted, value);
    }

    public bool IsFailed
    {
        get => _isFailed;
        private set => SetProperty(ref _isFailed, value);
    }

    public bool IsCancelled
    {
        get => _isCancelled;
        private set => SetProperty(ref _isCancelled, value);
    }

    public bool CanRetry
    {
        get => _canRetry;
        private set => SetProperty(ref _canRetry, value);
    }

    public bool CanCancel
    {
        get => _canCancel;
        private set => SetProperty(ref _canCancel, value);
    }

    /// <summary>Applies a new execution event to this card.</summary>
    public void Apply(ToolExecutionEvent execution)
    {
        var duration = execution.Duration is { } elapsed
            ? UiText.Format("Strings.ToolDurationFormat", " · {0:F1} с", elapsed.TotalSeconds)
            : "";
        StatusText = execution.Status switch
        {
            ToolExecutionStatus.Started => UiText.Get("Strings.ToolStarted", "Ожидание результата..."),
            ToolExecutionStatus.AwaitingApproval => UiText.Get("Strings.ToolAwaitingApproval", "Ожидание подтверждения пользователя..."),
            ToolExecutionStatus.Completed => UiText.Format("Strings.ToolCompleted", "Завершено{0}", duration),
            ToolExecutionStatus.Failed => UiText.Format("Strings.ToolFailed", "Ошибка{0}", duration),
            ToolExecutionStatus.Cancelled => UiText.Format("Strings.ToolCancelled", "Отменено{0}", duration),
            _ => execution.Status.ToString()
        };
        IsCompleted = execution.Status == ToolExecutionStatus.Completed;
        IsFailed = execution.Status == ToolExecutionStatus.Failed;
        IsCancelled = execution.Status == ToolExecutionStatus.Cancelled;
        Output = execution.Status == ToolExecutionStatus.Failed ? execution.Error ?? "" : execution.Output ?? "";
        CanRetry = execution.Status is ToolExecutionStatus.Completed or ToolExecutionStatus.Failed;
        CanCancel = execution.Status is ToolExecutionStatus.Started or ToolExecutionStatus.AwaitingApproval;
    }
}
