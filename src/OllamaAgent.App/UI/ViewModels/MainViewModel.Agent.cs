using System.Diagnostics;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    private long ImageBytesTotal => Attachments.Where(x => x.IsImage && x.ImageBase64 is not null).Sum(x => (long)x.ImageBase64!.Length * 3 / 4);

    private long AttachmentBytesTotal => Attachments.Where(x => x.Attachment is not null).Sum(x => (long)Encoding.UTF8.GetByteCount(x.Attachment!.Content));

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (_activeRun is not null) return;
        var text = Prompt.Trim();
        if (string.IsNullOrEmpty(text) && Attachments.Count == 0) return;
        Prompt = "";
        var images = Attachments.Where(x => x.ImageBase64 is not null).Select(x => x.ImageBase64!).ToArray();
        var attachments = Attachments.Where(x => x.Attachment is not null).Select(x => x.Attachment!).ToArray();
        Attachments.Clear();
        await AddMessageAsync(new(
            MessageRole.User, text, DateTimeOffset.Now,
            Images: images.Length > 0 ? images : null,
            Attachments: attachments.Length > 0 ? attachments : null));
        await RunPromptAsync();
    }

    [RelayCommand]
    private async Task AttachImagesAsync()
    {
        foreach (var path in await _ui.PickImagesAsync())
        {
            var name = Path.GetFileName(path);
            try
            {
                var size = new FileInfo(path).Length;
                if (size > Constants.MaxImageBytes)
                {
                    await ReportAttachmentProblemAsync(UiText.Format("Strings.AttachmentTooLarge", "Файл «{0}» слишком большой: {1} байт (лимит {2}).", name, size, Constants.MaxImageBytes));
                    continue;
                }

                if (Attachments.Count(x => x.IsImage) >= Constants.MaxImagesPerMessage)
                {
                    await ReportAttachmentProblemAsync(UiText.Format("Strings.TooManyImages", "Слишком много изображений (лимит {0}).", Constants.MaxImagesPerMessage));
                    break;
                }

                if (ImageBytesTotal + size > Constants.MaxImagesTotalBytes)
                {
                    await ReportAttachmentProblemAsync(UiText.Format("Strings.ImagesTotalTooLarge", "Суммарный размер изображений превышает {0} байт.", Constants.MaxImagesTotalBytes));
                    break;
                }

                var bytes = await File.ReadAllBytesAsync(path);
                Attachments.Add(new AttachmentChipViewModel(name, true, Convert.ToBase64String(bytes), null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Error("Image attachment read failed", ex, "ui");
                await ReportAttachmentProblemAsync(UiText.Format("Strings.AttachmentReadFailed", "Не удалось прочитать файл «{0}»: {1}", name, ex.Message));
            }
        }
    }

    [RelayCommand]
    private async Task AttachFilesAsync()
    {
        foreach (var path in await _ui.PickTextFilesAsync())
        {
            var name = Path.GetFileName(path);
            if (Attachments.Count(x => !x.IsImage) >= Constants.MaxAttachmentsPerMessage)
            {
                await ReportAttachmentProblemAsync(UiText.Format("Strings.TooManyAttachments", "Слишком много вложений (лимит {0}).", Constants.MaxAttachmentsPerMessage));
                break;
            }

            try
            {
                var size = new FileInfo(path).Length;
                if (size > Constants.MaxAttachmentBytes)
                {
                    await ReportAttachmentProblemAsync(UiText.Format("Strings.AttachmentTooLarge", "Файл «{0}» слишком большой: {1} байт (лимит {2}).", name, size, Constants.MaxAttachmentBytes));
                    continue;
                }

                if (AttachmentBytesTotal + size > Constants.MaxAttachmentTotalBytes)
                {
                    await ReportAttachmentProblemAsync(UiText.Format("Strings.AttachmentsTotalTooLarge", "Суммарный размер вложений превышает {0} байт.", Constants.MaxAttachmentTotalBytes));
                    break;
                }

                var text = await File.ReadAllTextAsync(path);
                Attachments.Add(new AttachmentChipViewModel(name, false, null, new ChatAttachment(name, MimeFor(path), text)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Error("File attachment read failed", ex, "ui");
                await ReportAttachmentProblemAsync(UiText.Format("Strings.AttachmentReadFailed", "Не удалось прочитать файл «{0}»: {1}", name, ex.Message));
            }
        }
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentChipViewModel? chip)
    {
        if (chip is not null) Attachments.Remove(chip);
    }

    private Task ReportAttachmentProblemAsync(string message)
        => AddMessageAsync(new ChatMessage(MessageRole.Tool, message, DateTimeOffset.Now), persist: false);

    private static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" => "text/markdown",
        ".json" => "application/json",
        ".csv" => "text/csv",
        ".xml" => "text/xml",
        ".yml" or ".yaml" => "text/yaml",
        _ => "text/plain"
    };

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
            await AddMessageAsync(new(MessageRole.Tool, UiText.Get("Strings.GenerationStopped", "Генерация остановлена."), DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            _logger.Error("Agent run failed", ex, "ui");
            ResetStreamingCard();
            await AddMessageAsync(new(MessageRole.Tool, UiText.Format("Strings.AgentError", "Ошибка агента: {0}", ex.Message), DateTimeOffset.Now));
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
        RunDurationStatus = UiText.Format("Strings.RunningFormat", "Выполняется · {0:F1} с", 0.0);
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
            RunDurationStatus = FormatRunStatus(
                _lastMetrics is { } metrics
                    ? UiText.Format("Strings.RunCompletedFormat", "Завершено · {0:F1} с · {1} ток. · {2:F1} ток/с", elapsed, metrics.CompletionTokens, FormatTokenSpeed(metrics))
                    : UiText.Format("Strings.RunCompletedShort", "Завершено · {0:F1} с", elapsed),
                _lastMetrics);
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
        RunDurationStatus = FormatRunStatus(
            elapsed is { } seconds
                ? UiText.Format("Strings.RunRunningFormat", "Выполняется · {0:F1} с · {1} ток. · {2:F1} ток/с", seconds, metrics.CompletionTokens, FormatTokenSpeed(metrics))
                : UiText.Format("Strings.RunCompletedTokensFormat", "Завершено · {0} ток. · {1:F1} ток/с", metrics.CompletionTokens, FormatTokenSpeed(metrics)),
            metrics);
    }

    /// <summary>Appends the prompt/context usage to the run status or replaces it with a near-limit warning.</summary>
    private string FormatRunStatus(string status, AgentMetrics? metrics)
    {
        var context = ContextWindow;
        if (metrics is null || context <= 0) return status;
        var usage = UiText.Format("Strings.ContextTokensFormat", "контекст {0}/{1} ток.", metrics.PromptTokens, context);
        if (metrics.PromptTokens >= context * Constants.ContextWarningRatio)
            return status + " · " + UiText.Format("Strings.ContextNearLimitWarning", "внимание: контекст почти заполнен ({0}/{1} ток.).", metrics.PromptTokens, context);
        return status + " · " + usage;
    }

    private static double FormatTokenSpeed(AgentMetrics metrics)
        => metrics.Duration is { TotalSeconds: > 0 } duration ? metrics.CompletionTokens / duration.TotalSeconds : 0;

    private void UpdateAgentState(AgentRunState state)
    {
        var (stateText, stateCode) = state switch
        {
            AgentRunState.Connecting => (UiText.Get("Strings.StateConnecting", "● Connecting"), "connecting"),
            AgentRunState.Generating => (UiText.Get("Strings.StateGenerating", "● Generating"), "generating"),
            AgentRunState.ExecutingTool => (UiText.Get("Strings.StateExecutingTool", "● Executing tool"), "tool"),
            AgentRunState.Completed => (UiText.Get("Strings.StateCompleted", "● Completed"), "ok"),
            AgentRunState.Failed => (UiText.Get("Strings.StateFailed", "● Failed"), "error"),
            _ => ("● Ollama", "pending")
        };
        (ConnectionStatus, ConnectionState) = (stateText, stateCode);
        if (state == AgentRunState.Generating) ResetStreamingCard();
        if (state is AgentRunState.Connecting or AgentRunState.Generating or AgentRunState.ExecutingTool)
            RunDurationStatus = UiText.Format("Strings.StateDurationFormat", "{0} · {1:F1} с", stateText.TrimStart('●', ' '), _runStopwatch?.Elapsed.TotalSeconds ?? 0);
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
