namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>
    /// Observes a task started from a synchronous property-change hook, which cannot await. Each of those
    /// operations already handles the failures it expects; this catches the rest, so that an unexpected one
    /// reaches the log instead of dying with the task and leaving the UI half-updated in silence.
    /// </summary>
    private void LogIfFaulted(Task task, string operation)
        => task.ContinueWith(
            faulted => _logger.Error($"{operation} failed", faulted.Exception, "ui"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
}
