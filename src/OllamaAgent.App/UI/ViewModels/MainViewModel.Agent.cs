using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (_activeRun is not null) return;
        var text = Prompt.Trim();
        if (string.IsNullOrEmpty(text)) return;
        Prompt = "";
        await AddMessageAsync(new(MessageRole.User, text, DateTimeOffset.Now));
        await RunPromptAsync();
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _activeRun?.Cancel();

    private bool CanStop => IsRunning;

    private async Task RunPromptAsync()
    {
        try
        {
            var enabledTools = Tools.Where(x => x.IsChecked).Select(x => x.Name).ToArray();
            var answer = await ExecuteAgentRunAsync(cancellationToken =>
                _agent.RunAsync(SelectedModel ?? AgentSettings.DefaultModel, _conversation.History, enabledTools, cancellationToken));
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
        }
        catch (OperationCanceledException)
        {
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Tool, "Генерация остановлена.", DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            _logger.Error("Agent run failed", ex, "ui");
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Tool, $"Ошибка агента: {ex.Message}", DateTimeOffset.Now));
        }
    }

    private async Task<string> ExecuteAgentRunAsync(Func<CancellationToken, Task<string>> operation)
    {
        using var runCancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var version = ++_runVersion;
        _activeRun = runCancellation;
        _runCompletion = completion;
        _lastMetrics = null;
        _runStopwatch = Stopwatch.StartNew();
        RunDurationStatus = "Выполняется · 0,0 с";
        IsRunning = true;

        // Events are subscribed per run and gated by the run version, so a callback queued by a cancelled or
        // superseded run can never touch the conversation that replaced it (for example after a project
        // switch). The workflow journal keeps its own persistent subscription in WireAgentEvents.
        var agent = _agent;
        EventHandler<AgentRunState> onState = (_, state) => Post(version, () => UpdateAgentState(state));
        EventHandler<ChatMessage> onMessage = (_, message) => Post(version, async () => await AddMessageAsync(message, addToHistory: false));
        EventHandler<ToolExecutionEvent> onTool = (_, execution) => Post(version, () => UpdateToolCard(execution));
        EventHandler<string> onDelta = (_, delta) => Post(version, () => AppendStreamingDelta(delta));
        EventHandler<AgentMetrics> onMetrics = (_, metrics) => Post(version, () => UpdateMetrics(metrics));
        agent.StateChanged += onState;
        agent.MessageAdded += onMessage;
        agent.ToolExecutionChanged += onTool;
        agent.ContentDelta += onDelta;
        agent.MetricsChanged += onMetrics;
        try
        {
            return await operation(runCancellation.Token);
        }
        finally
        {
            agent.StateChanged -= onState;
            agent.MessageAdded -= onMessage;
            agent.ToolExecutionChanged -= onTool;
            agent.ContentDelta -= onDelta;
            agent.MetricsChanged -= onMetrics;
            _runStopwatch?.Stop();
            var elapsed = _runStopwatch?.Elapsed.TotalSeconds ?? 0;
            RunDurationStatus = _lastMetrics is { } metrics
                ? $"Завершено · {elapsed:F1} с · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с"
                : $"Завершено · {elapsed:F1} с";
            if (ReferenceEquals(_activeRun, runCancellation)) _activeRun = null;
            if (ReferenceEquals(_runCompletion, completion)) _runCompletion = null;
            _runStopwatch = null;
            IsRunning = false;
            completion.TrySetResult();
        }
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread only while <paramref name="version"/> is still the current run.</summary>
    private void Post(int version, Action action)
        => _ui.Post(() => { if (version == _runVersion && _activeRun is not null) action(); });

    private async Task CancelActiveRunAsync()
    {
        _activeRun?.Cancel();
        var completion = _runCompletion;
        if (completion is not null) await completion.Task;
    }

    private void AppendStreamingDelta(string delta)
    {
        if (string.IsNullOrEmpty(delta)) return;
        if (_streaming is null)
        {
            _streaming = new StreamingMessageViewModel();
            ConversationItems.Add(_streaming);
        }

        _streaming.Content += delta;
        RequestScroll();
    }

    private void ResetStreamingCard()
    {
        if (_streaming is null) return;
        ConversationItems.Remove(_streaming);
        _streaming = null;
    }

    private void UpdateMetrics(AgentMetrics metrics)
    {
        _lastMetrics = metrics;
        var elapsed = _runStopwatch?.Elapsed.TotalSeconds;
        RunDurationStatus = elapsed is { } seconds
            ? $"Выполняется · {seconds:F1} с · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с"
            : $"Завершено · {metrics.CompletionTokens} ток. · {FormatTokenSpeed(metrics):F1} ток/с";
    }

    private static double FormatTokenSpeed(AgentMetrics metrics)
        => metrics.Duration is { TotalSeconds: > 0 } duration ? metrics.CompletionTokens / duration.TotalSeconds : 0;

    private void UpdateAgentState(AgentRunState state)
    {
        (ConnectionStatus, ConnectionState) = state switch
        {
            AgentRunState.Connecting => ("● Connecting", "connecting"),
            AgentRunState.Generating => ("● Generating", "generating"),
            AgentRunState.ExecutingTool => ("● Executing tool", "tool"),
            AgentRunState.Completed => ("● Completed", "ok"),
            AgentRunState.Failed => ("● Failed", "error"),
            _ => ("● Ollama", "pending")
        };
        if (state == AgentRunState.Generating) ResetStreamingCard();
        if (state is AgentRunState.Connecting or AgentRunState.Generating or AgentRunState.ExecutingTool)
            RunDurationStatus = $"{state} · {_runStopwatch?.Elapsed.TotalSeconds:F1} с";
    }

    [RelayCommand]
    private async Task RetryToolAsync(ToolCardViewModel card)
    {
        if (_activeRun is not null) return;
        try
        {
            var answer = await ExecuteAgentRunAsync(cancellationToken =>
                _agent.RetryToolAndContinueAsync(
                    SelectedModel ?? AgentSettings.DefaultModel,
                    _conversation.History,
                    new ChatToolCall(card.CallId, card.Name, card.Arguments),
                    cancellationToken));
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Assistant, answer, DateTimeOffset.Now));
        }
        catch (OperationCanceledException)
        {
            ResetStreamingCard();
        }
        catch (Exception ex)
        {
            ResetStreamingCard();
            _logger.Error("Tool retry failed", ex, "ui");
        }
    }

    [RelayCommand]
    private void CancelTool(ToolCardViewModel card) => _agent.CancelStep(card.CallId);

    [RelayCommand]
    private async Task EditMessageAsync(MessageViewModel message)
    {
        ChatHistoryActions.EditLastUserMessage(_conversation.History, message.Content);
        await RefreshMessagesAsync();
        Prompt = message.Content;
    }

    [RelayCommand]
    private async Task RegenerateAsync()
    {
        if (_activeRun is not null) return;
        ChatHistoryActions.PrepareRegeneration(_conversation.History);
        await RefreshMessagesAsync();
        await RunPromptAsync();
    }
}
