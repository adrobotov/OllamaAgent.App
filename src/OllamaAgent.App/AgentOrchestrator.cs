using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public enum AgentRunState { Connecting, Generating, ExecutingTool, Completed, Failed }

public sealed class AgentOrchestrator(IOllamaClient ollama, AgentTools tools, int maxHistoryMessages = 100, IPlanApproval? planApproval = null)
{
    public event EventHandler<AgentRunState>? StateChanged;
    public event EventHandler<ChatMessage>? MessageAdded;
    public event EventHandler<ToolExecutionEvent>? ToolExecutionChanged;
    public bool PlanningMode { get; set; }
    public WorkflowJournal? Journal { get; init; }

    private readonly Dictionary<string, CancellationTokenSource> _activeSteps = [];
    private readonly object _stepSync = new();

    private void Report(ToolExecutionEvent execution)
    {
        ToolExecutionChanged?.Invoke(this, execution);
        Journal?.Record(execution);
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
        var argument = GetToolArgument(call.Arguments);
        var startedAt = DateTimeOffset.UtcNow;
        Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Started, startedAt));
        if (tools.RequiresApproval(call.Name))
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

    private void SetState(AgentRunState state) => StateChanged?.Invoke(this, state);

    public Task<string> RunAsync(string model, IList<ChatMessage> history, CancellationToken cancellationToken = default) => RunAsync(model, history, tools.Names, cancellationToken);

    public async Task<string> RunAsync(string model, IList<ChatMessage> history, IEnumerable<string> enabledTools, CancellationToken cancellationToken = default)
    {
        SetState(AgentRunState.Connecting);
        try
        {
            var executedCalls = new Dictionary<string, string>();
            for (var turn = 0; turn < 8; turn++)
            {
                TrimHistory(history);
                SetState(AgentRunState.Generating);
                var response = await ollama.ChatTurnAsync(model, history.ToArray(), tools.GetDefinitions(enabledTools), cancellationToken);
                if (response.ToolCalls.Count == 0)
                {
                    SetState(AgentRunState.Completed);
                    return response.Content;
                }

                if (PlanningMode && turn == 0 && planApproval is not null
                    && !await planApproval.ConfirmAsync(new AgentPlan(response.ToolCalls), cancellationToken))
                    throw new OperationCanceledException("The execution plan was rejected.", cancellationToken);

                history.Add(new ChatMessage(MessageRole.Assistant, response.Content, DateTimeOffset.Now, ToolCalls: response.ToolCalls));
                MessageAdded?.Invoke(this, history[^1]);
                var repeated = false;
                var lastOutput = "";
                foreach (var call in response.ToolCalls)
                {
                    SetState(AgentRunState.ExecutingTool);
                    var argument = GetToolArgument(call.Arguments);
                    var signature = $"{call.Name}\n{argument}";
                    var startedAt = DateTimeOffset.UtcNow;
                    Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Started, startedAt));
                    if (tools.RequiresApproval(call.Name))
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
                        {
                            Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Cancelled,
                                startedAt, DateTimeOffset.UtcNow, result.Output));
                            throw new OperationCanceledException("Tool step cancelled.", step.Token);
                        }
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
                    history.Add(new ChatMessage(MessageRole.Tool, result.Output, DateTimeOffset.Now, call.Name));
                    MessageAdded?.Invoke(this, history[^1]);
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
        catch
        {
            SetState(AgentRunState.Failed);
            throw;
        }
    }

    private void TrimHistory(IList<ChatMessage> history)
    {
        while (history.Count > Math.Max(2, maxHistoryMessages)) history.RemoveAt(0);
    }

    private async Task<string> GetFinalAnswerAsync(string model, IList<ChatMessage> history, string fallback, CancellationToken cancellationToken)
    {
        var response = await ollama.ChatTurnAsync(model, history.ToArray(), [], cancellationToken);
        return string.IsNullOrWhiteSpace(response.Content) ? fallback : response.Content;
    }

    private static string GetToolArgument(string arguments)
    {
        using var document = System.Text.Json.JsonDocument.Parse(arguments);
        return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && document.RootElement.TryGetProperty("argument", out var argument)
            ? argument.GetString() ?? ""
            : document.RootElement.ValueKind == System.Text.Json.JsonValueKind.String
                ? document.RootElement.GetString() ?? ""
                : arguments;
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
