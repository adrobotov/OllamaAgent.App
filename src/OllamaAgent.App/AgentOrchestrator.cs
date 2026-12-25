using System.Text.Json;
using System.Text.Json.Serialization;

namespace OllamaAgent.App;

public enum AgentRunState { Connecting, Generating, ExecutingTool, Completed, Failed }

public sealed class AgentOrchestrator(
    IOllamaClient ollama,
    AgentTools tools,
    int maxHistoryMessages = Constants.DefaultMaxHistoryMessages,
    IPlanApproval? planApproval = null,
    IAppLogger? logger = null,
    ISystemPromptBuilder? systemPromptBuilder = null,
    GenerationOptions? generationOptions = null,
    string? systemPrompt = null)
{
    public event EventHandler<AgentRunState>? StateChanged;
    public event EventHandler<ChatMessage>? MessageAdded;
    public event EventHandler<ToolExecutionEvent>? ToolExecutionChanged;
    public event EventHandler<string>? ContentDelta;
    public event EventHandler<AgentMetrics>? MetricsChanged;
    public bool PlanningMode { get; set; }
    public WorkflowJournal? Journal { get; init; }

    private readonly IAppLogger _logger = logger ?? NullAppLogger.Instance;
    private readonly ISystemPromptBuilder? _systemPromptBuilder = systemPromptBuilder;
    private readonly GenerationOptions? _generationOptions = generationOptions;
    private readonly string? _customSystemPrompt = systemPrompt;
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
        => (await ExecuteStepAsync(call, cancellationToken)).Result;

    /// <summary>
    /// Runs a single tool call through its full lifecycle: argument validation, approval notice, the
    /// cancellable execution itself and the matching completion, cancellation or failure report.
    /// </summary>
    /// <param name="completedCalls">
    /// When supplied, identical calls already made during this run are answered from the cache instead of
    /// being executed again; this is what stops the model from looping on the same tool call.
    /// </param>
    private async Task<ToolStepOutcome> ExecuteStepAsync(ChatToolCall call, CancellationToken cancellationToken, Dictionary<string, string>? completedCalls = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var displayArgument = ToolArgumentParser.GetDisplayArgument(call.Arguments);
        Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Started, startedAt));

        if (!ToolArgumentParser.TryGetArgument(call.Arguments, out var argument, out var argumentError))
        {
            Report(new(call.Id, call.Name, displayArgument, ToolExecutionStatus.Failed, startedAt, DateTimeOffset.UtcNow, Error: argumentError));
            return new ToolStepOutcome(new ToolResult(false, argumentError!), false, false);
        }

        if (tools.RequiresApproval(call.Name, argument))
            Report(new(call.Id, call.Name, argument, ToolExecutionStatus.AwaitingApproval, startedAt));

        var step = BeginStep(call.Id, cancellationToken);
        try
        {
            var repeated = false;
            ToolResult result;
            var signature = $"{call.Name}\n{argument}";
            if (completedCalls is not null && completedCalls.TryGetValue(signature, out var cachedOutput))
            {
                result = new ToolResult(true, cachedOutput);
                repeated = true;
            }
            else
            {
                result = await tools.ExecuteAsync(call.Name, argument, step.Token);
                if (completedCalls is not null) completedCalls[signature] = result.Output;
            }

            if (step.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Report(new(call.Id, call.Name, argument, ToolExecutionStatus.Cancelled, startedAt, DateTimeOffset.UtcNow,
                    string.IsNullOrWhiteSpace(result.Output) ? "Шаг отменён пользователем." : result.Output));
                return new ToolStepOutcome(result, true, repeated);
            }

            Report(new(call.Id, call.Name, argument, result.Success ? ToolExecutionStatus.Completed : ToolExecutionStatus.Failed,
                startedAt, DateTimeOffset.UtcNow, result.Output, result.Success ? null : result.Output));
            return new ToolStepOutcome(result, false, repeated);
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
    }

    /// <param name="Cancelled">The step was cancelled on its own while the run itself kept going.</param>
    /// <param name="Repeated">The tool was not executed again because the same call already ran in this run.</param>
    private sealed record ToolStepOutcome(ToolResult Result, bool Cancelled, bool Repeated);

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
        // A skill may have narrowed the tool list during the previous run; every run starts unrestricted.
        tools.ResetSkillRestriction();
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
                    delta => ContentDelta?.Invoke(this, delta),
                    _generationOptions);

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
                    var step = await ExecuteStepAsync(call, cancellationToken, executedCalls);
                    if (step.Cancelled) throw new OperationCanceledException("Tool step cancelled.", cancellationToken);
                    repeated |= step.Repeated;
                    lastOutput = step.Result.Output;

                    var toolMessage = new ChatMessage(MessageRole.Tool, step.Result.Output, DateTimeOffset.Now, call.Name, ToolCallId: call.Id);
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
        var window = BuildHistoryWindow(history);
        var skillsPrompt = _systemPromptBuilder?.Build();
        var prompt = string.Join("\n\n", new[] { _customSystemPrompt, skillsPrompt }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.Trim()));
        if (!string.IsNullOrWhiteSpace(prompt)) window.Insert(0, new ChatMessage(MessageRole.System, prompt, DateTimeOffset.Now));
        return window;
    }

    private List<ChatMessage> BuildHistoryWindow(IList<ChatMessage> history)
    {
        var maximum = Math.Max(Constants.MinimumHistoryMessages, maxHistoryMessages);
        if (history.Count <= maximum) return [.. history];

        // The window is a contiguous tail of the history, so the only way to split a tool exchange is to cut
        // between an assistant turn that asked for tools and the tool answers that follow it. Walking the
        // boundary backwards to the start of that turn keeps the pair whole and preserves the context a
        // forward skip would throw away.
        var start = history.Count - maximum;
        while (start > 0 && !IsSafeWindowStart(history, start)) start--;

        var window = history.Skip(start).ToList();
        if (start > 0)
        {
            var summary = Summarize(history.Take(start));
            if (!string.IsNullOrWhiteSpace(summary))
                window.Insert(0, new ChatMessage(MessageRole.System, summary, DateTimeOffset.Now));
        }

        return window;
    }

    /// <summary>
    /// A window may only begin with a message that does not belong to the previous turn: never a tool answer,
    /// and never the message that follows an assistant turn which asked for tools.
    /// </summary>
    private static bool IsSafeWindowStart(IList<ChatMessage> history, int index)
    {
        if (history[index].Role == MessageRole.Tool) return false;
        if (index == 0) return true;
        return history[index - 1].ToolCalls is not { Count: > 0 };
    }

    private static string Summarize(IEnumerable<ChatMessage> messages)
    {
        var list = messages.ToList();
        var parts = list
            .Where(message => message.Role == MessageRole.User)
            .Select(message => message.Content.Replace('\r', ' ').Replace('\n', ' ').Trim())
            .Where(content => content.Length > 0)
            .TakeLast(Constants.MaxSummaryUserMessages)
            .Select(content => content.Length <= Constants.MaxSummaryLength ? content : content[..Constants.MaxSummaryLength] + "…")
            .ToArray();
        var summary = parts.Length == 0 ? "" : "Ранее в диалоге: " + string.Join(" | ", parts);
        // Tool calls of the dropped part are summarized by name so the model still knows which
        // instruments already ran; the assistant/tool pairs themselves stay whole at the window edge.
        var tools = list
            .Where(message => message.Role == MessageRole.Assistant && message.ToolCalls is { Count: > 0 })
            .SelectMany(message => message.ToolCalls!)
            .Select(call => call.Name)
            .Distinct(StringComparer.Ordinal)
            .TakeLast(Constants.MaxSummaryTools)
            .ToArray();
        if (tools.Length == 0) return summary;
        var toolsLine = "Инструменты: " + string.Join(", ", tools) + ".";
        return summary.Length == 0 ? toolsLine : summary + " " + toolsLine;
    }

    private async Task<string> GetFinalAnswerAsync(string model, IList<ChatMessage> history, string fallback, CancellationToken cancellationToken)
    {
        var response = await ollama.ChatTurnAsync(
            model,
            BuildRequestWindow(history),
            [],
            cancellationToken,
            delta => ContentDelta?.Invoke(this, delta),
            _generationOptions);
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

/// <summary>
/// JSON schema of a tool's arguments, in the shape Ollama expects for <c>function.parameters</c>.
/// </summary>
/// <remarks>
/// The typed members cover the flat schema the built-in tools use. <see cref="Extra"/> carries every other
/// keyword verbatim, which is what an MCP <c>inputSchema</c> needs: nested objects, arrays, enums and
/// <c>additionalProperties</c> survive the round-trip without a bespoke converter. Keys must not repeat the
/// declared members (<c>type</c>, <c>properties</c>, <c>required</c>) — System.Text.Json refuses to write the
/// same name twice.
/// </remarks>
public sealed record ToolParameters(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("properties")] IReadOnlyDictionary<string, ToolProperty> Properties,
    [property: JsonPropertyName("required")] IReadOnlyList<string> Required)
{
    /// <summary>Schema keywords the typed members do not model; written next to them unchanged.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}

/// <summary>One property of a <see cref="ToolParameters"/> object, plus any keywords left unmodelled.</summary>
public sealed record ToolProperty(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("description")] string Description)
{
    /// <summary>Schema keywords the typed members do not model; written next to them unchanged.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}
