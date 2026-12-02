using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public enum AgentRunState { Connecting, Generating, ExecutingTool, Completed, Failed }

public sealed class AgentOrchestrator(IOllamaClient ollama, AgentTools tools, int maxHistoryMessages = Constants.DefaultMaxHistoryMessages, IPlanApproval? planApproval = null, IAppLogger? logger = null)
{
    public event EventHandler<AgentRunState>? StateChanged;
    public event EventHandler<ChatMessage>? MessageAdded;
    public event EventHandler<ToolExecutionEvent>? ToolExecutionChanged;
    public event EventHandler<string>? ContentDelta;
    public event EventHandler<AgentMetrics>? MetricsChanged;
    public bool PlanningMode { get; set; }
    public WorkflowJournal? Journal { get; init; }

    private readonly IAppLogger _logger = logger ?? NullAppLogger.Instance;
    private readonly Dictionary<string, CancellationTokenSource> _activeSteps = [];
    private readonly object _stepSync = new();

    private void Report(ToolExecutionEvent execution)
    {
        if (execution.Status is ToolExecutionStatus.Failed or ToolExecutionStatus.Cancelled)
            _logger.Warning($"Tool {execution.Status}: {execution.Name}", "agent");
        ToolExecutionChanged?.Invoke(this, execution);
        Journal?.Record(execution);
    }

    private void ReportMetrics(ChatTurn turn)
    {
        if (turn.EvalCount is not { } completionTokens) return;
        _logger.Info($"Metrics: prompt={turn.PromptEvalCount ?? 0} completion={completionTokens} duration={turn.EvalDuration}", "agent");
        MetricsChanged?.Invoke(this, new AgentMetrics(turn.PromptEvalCount ?? 0, completionTokens, turn.EvalDuration));
    }

    public bool CancelStep(string callId)
    {
        CancellationTokenSource? source;
        lock (_stepSync) _activeSteps.TryGetValue(callId, out source);
        if (source is null) return false;
        try { source.Cancel(); }
        catch (ObjectDisposedException) { return false; }
        return true;
    }

    private CancellationTokenSource BeginStep(string callId, CancellationToken cancellationToken)
    {
        var step = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_stepSync) _activeSteps[callId] = step;
        return step;
    }

    private void EndStep(string callId, CancellationTokenSource step)
    {
        lock (_stepSync) _activeSteps.Remove(callId);
        step.Dispose();
    }

    public async Task<ToolResult> RetryToolAsync(ChatToolCall call, CancellationToken cancellationToken = default)
    {
        var displayArgument = ToolArgumentParser.GetDisplayArgument(call.Arguments);
        var startedAt = DateTimeOffset.UtcNow;
        Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Started, startedAt));

        if (!ToolArgumentParser.TryGetArgument(call.Arguments, out var argument, out var argumentError))
        {
            Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Failed,
                startedAt, DateTimeOffset.UtcNow, Error: argumentError));
            return new ToolResult(false, argumentError!);
        }

        if (tools.RequiresApproval(call.Name, argument))
            Report(new(call.Id, call.Name, argument, ToolExecutionStatus.AwaitingApproval, startedAt));

        var step = BeginStep(call.Id, cancellationToken);
        try
        {
            var result = await tools.ExecuteAsync(call.Name, argument, step.Token);
            if (step.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Cancelled,
                    startedAt, DateTimeOffset.UtcNow, result.Output));
                return result;
            }
            Report(new(call.Id, call.Name, argument,
                result.Success ? ToolExecutionStatus.Completed : ToolExecutionStatus.Failed,
                startedAt, DateTimeOffset.UtcNow, result.Output, result.Success ? null : result.Output));
            return result;
        }
        catch (OperationCanceledException) when (step.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Cancelled,
                startedAt, DateTimeOffset.UtcNow, "Шаг отменён пользователем."));
            throw;
        }
        catch (Exception ex)
        {
            Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Failed,
                startedAt, DateTimeOffset.UtcNow, Error: ex.Message));
            throw;
        }
        finally
        {
            EndStep(call.Id, step);
        }
    }

    public async Task<string> RetryToolAndContinueAsync(string model, IList<ChatMessage> history, ChatToolCall call, CancellationToken cancellationToken = default)
    {
        SetState(AgentRunState.ExecutingTool);
        try
        {
            var result = await RetryToolAsync(call, cancellationToken);
            var toolMessage = new ChatMessage(MessageRole.Tool, result.Output, DateTimeOffset.Now, call.Name, ToolCallId: call.Id);
            var replaced = false;
            for (var index = history.Count - 1; index >= 0; index--)
            {
                if (history[index].Role == MessageRole.Tool
                    && string.Equals(history[index].ToolCallId, call.Id, StringComparison.Ordinal))
                {
                    history[index] = toolMessage;
                    replaced = true;
                    break;
                }
            }
            if (!replaced) history.Add(toolMessage);

            SetState(AgentRunState.Generating);
            var answer = await GetFinalAnswerAsync(model, history, result.Output, cancellationToken);
            SetState(AgentRunState.Completed);
            return answer;
        }
        catch (OperationCanceledException)
        {
            _logger.Warning("Tool retry cancelled", "agent");
            SetState(AgentRunState.Failed);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("Tool retry failed", ex, "agent");
            SetState(AgentRunState.Failed);
            throw;
        }
    }

    private void SetState(AgentRunState state)
    {
        _logger.Info($"Agent state: {state}", "agent");
        StateChanged?.Invoke(this, state);
    }

    public Task<string> RunAsync(string model, IList<ChatMessage> history, CancellationToken cancellationToken = default) => RunAsync(model, history, tools.Names, cancellationToken);

    public async Task<string> RunAsync(string model, IList<ChatMessage> history, IEnumerable<string> enabledTools, CancellationToken cancellationToken = default)
    {
        SetState(AgentRunState.Connecting);
        try
        {
            var executedCalls = new Dictionary<string, string>();
            for (var turn = 0; turn < Constants.MaxToolCallTurns; turn++)
            {
                SetState(AgentRunState.Generating);
                var response = await ollama.ChatTurnAsync(
                    model,
                    BuildRequestWindow(history),
                    tools.GetDefinitions(enabledTools),
                    cancellationToken,
                    delta => ContentDelta?.Invoke(this, delta));

                if (response.ToolCalls.Count == 0)
                {
                    ReportMetrics(response);
                    SetState(AgentRunState.Completed);
                    return response.Content;
                }

                if (PlanningMode && turn == 0 && planApproval is not null
                    && !await planApproval.ConfirmAsync(new AgentPlan(response.ToolCalls), cancellationToken))
                    throw new OperationCanceledException("The execution plan was rejected.", cancellationToken);

                var assistantMessage = new ChatMessage(MessageRole.Assistant, response.Content, DateTimeOffset.Now, ToolCalls: response.ToolCalls);
                history.Add(assistantMessage);
                MessageAdded?.Invoke(this, assistantMessage);

                var repeated = false;
                var lastOutput = "";
                foreach (var call in response.ToolCalls)
                {
                    SetState(AgentRunState.ExecutingTool);
                    var startedAt = DateTimeOffset.UtcNow;
                    var displayArgument = ToolArgumentParser.GetDisplayArgument(call.Arguments);
                    Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Started, startedAt));

                    if (!ToolArgumentParser.TryGetArgument(call.Arguments, out var argument, out var argumentError))
                    {
                        Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Failed,
                            startedAt, DateTimeOffset.UtcNow, Error: argumentError));
                        var errorMessage = new ChatMessage(MessageRole.Tool, argumentError!, DateTimeOffset.Now, call.Name, ToolCallId: call.Id);
                        history.Add(errorMessage);
                        MessageAdded?.Invoke(this, errorMessage);
                        lastOutput = argumentError!;
                        continue;
                    }

                    var signature = $"{call.Name}\n{argument}";
                    if (tools.RequiresApproval(call.Name, argument))
                        Report(new(call.Id, call.Name, argument, ToolExecutionStatus.AwaitingApproval, startedAt));
                    var step = BeginStep(call.Id, cancellationToken);
                    ToolResult result;
                    try
                    {
                        if (executedCalls.TryGetValue(signature, out var previousOutput))
                        {
                            result = new ToolResult(true, previousOutput);
                            repeated = true;
                        }
                        else
                        {
                            result = await tools.ExecuteAsync(call.Name, argument, step.Token);
                            executedCalls[signature] = result.Output;
                        }
                        if (step.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                            throw new OperationCanceledException("Tool step cancelled.", step.Token);
                        Report(new(call.Id, call.Name, argument, result.Success ? ToolExecutionStatus.Completed : ToolExecutionStatus.Failed, startedAt, DateTimeOffset.UtcNow, result.Output, result.Success ? null : result.Output));
                    }
                    catch (OperationCanceledException) when (step.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                        Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Cancelled, startedAt, DateTimeOffset.UtcNow, "Шаг отменён пользователем."));
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Failed, startedAt, DateTimeOffset.UtcNow, Error: ex.Message));
                        throw;
                    }
                    finally
                    {
                        EndStep(call.Id, step);
                    }
                    lastOutput = result.Output;
                    var toolMessage = new ChatMessage(MessageRole.Tool, result.Output, DateTimeOffset.Now, call.Name, ToolCallId: call.Id);
                    history.Add(toolMessage);
                    MessageAdded?.Invoke(this, toolMessage);
                }

                if (repeated)
                {
                    SetState(AgentRunState.Generating);
                    var final = await GetFinalAnswerAsync(model, history, lastOutput, cancellationToken);
                    SetState(AgentRunState.Completed);
                    return final;
                }
            }

            SetState(AgentRunState.Generating);
            var answer = await GetFinalAnswerAsync(model, history, "", cancellationToken);
            SetState(AgentRunState.Completed);
            return answer;
        }
        catch (OperationCanceledException)
        {
            _logger.Warning("Agent run cancelled", "agent");
            SetState(AgentRunState.Failed);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("Agent run failed", ex, "agent");
            SetState(AgentRunState.Failed);
            throw;
        }
    }

    private IReadOnlyList<ChatMessage> BuildRequestWindow(IList<ChatMessage> history)
    {
        var maximum = Math.Max(Constants.MinimumHistoryMessages, maxHistoryMessages);
        if (history.Count <= maximum) return history.ToArray();

        var start = history.Count - maximum;
        while (start < history.Count && history[start].Role == MessageRole.Tool) start++;

        var window = history.Skip(start).ToList();
        if (start > 0)
        {
            var summary = Summarize(history.Take(start));
            if (!string.IsNullOrWhiteSpace(summary))
                window.Insert(0, new ChatMessage(MessageRole.System, summary, DateTimeOffset.Now));
        }

        return window;
    }

    private static string Summarize(IEnumerable<ChatMessage> messages)
    {
        var parts = messages
            .Where(message => message.Role == MessageRole.User)
            .Select(message => message.Content.Replace('\r', ' ').Replace('\n', ' ').Trim())
            .Where(content => content.Length > 0)
            .TakeLast(Constants.MaxSummaryUserMessages)
            .Select(content => content.Length <= Constants.MaxSummaryLength ? content : content[..Constants.MaxSummaryLength] + "…")
            .ToArray();
        return parts.Length == 0 ? "" : "Ранее в диалоге: " + string.Join(" | ", parts);
    }

    private async Task<string> GetFinalAnswerAsync(string model, IList<ChatMessage> history, string fallback, CancellationToken cancellationToken)
    {
        var response = await ollama.ChatTurnAsync(
            model,
            BuildRequestWindow(history),
            [],
            cancellationToken,
            delta => ContentDelta?.Invoke(this, delta));
        ReportMetrics(response);
        return string.IsNullOrWhiteSpace(response.Content) ? fallback : response.Content;
    }
}

public sealed record ToolDefinition(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("function")] ToolFunction Function);

public sealed record ToolFunction(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("parameters")] ToolParameters Parameters);

public sealed record ToolParameters(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("properties")] IReadOnlyDictionary<string, ToolProperty> Properties,
    [property: JsonPropertyName("required")] IReadOnlyList<string> Required);

public sealed record ToolProperty(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("description")] string Description);
