using OllamaAgent.App;
using System.Net;

namespace OllamaAgent.Tests;

public sealed class AgentOrchestratorTests
{
    [Fact]
    public async Task AgentOrchestrator_AcceptsIoOllamaClientFake()
    {
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("fake answer"), new AgentTools());

        var answer = await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Equal("fake answer", answer);
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesModelToolCallBeforeFinalAnswer()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"The tool was executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("The tool was executed.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Contains("\"tools\":[{\"type\":\"function\",\"function\":{\"name\":\"filesystem\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_PrependsTheSystemPromptToEveryRequestWithoutStoringIt()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"process\",\"arguments\":{}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), systemPromptBuilder: new StubSystemPromptBuilder("You are a local agent.")).RunAsync("test", history);

        Assert.Contains("\"role\":\"system\",\"content\":\"You are a local agent.\"", handler.RequestBodies[0]);
        Assert.Contains("\"role\":\"system\",\"content\":\"You are a local agent.\"", handler.RequestBodies[1]);
        Assert.DoesNotContain(history, message => message.Role == MessageRole.System);
    }

    [Fact]
    public async Task AgentOrchestrator_SendsNoSystemMessageWhenTheBuilderIsEmpty()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n", "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), systemPromptBuilder: new StubSystemPromptBuilder("   ")).RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);
        await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.All(handler.RequestBodies, body => Assert.DoesNotContain("\"role\":\"system\"", body));
    }

    [Fact]
    public async Task AgentOrchestrator_MergesCustomSystemPromptWithTheSkillsPrompt()
    {
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(
            new OllamaClient(client),
            new AgentTools(),
            systemPromptBuilder: new StubSystemPromptBuilder("Skills prompt."),
            systemPrompt: "Custom instruction.").RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Contains("\"role\":\"system\",\"content\":\"Custom instruction.\\n\\nSkills prompt.\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_PassesGenerationOptionsToTheClient()
    {
        var fake = new FakeOllamaClient("answer");
        var options = new GenerationOptions { Temperature = 0.4, NumContext = 4096, KeepAlive = "5m" };

        await new AgentOrchestrator(fake, new AgentTools(), generationOptions: options)
            .RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Same(options, fake.LastOptions);
    }

    [Fact]
    public async Task AgentOrchestrator_KeepsTheSummaryBehindTheSystemPrompt()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "dropped question", DateTimeOffset.Now),
            new(MessageRole.User, "middle question", DateTimeOffset.Now),
            new(MessageRole.User, "latest question", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2, systemPromptBuilder: new StubSystemPromptBuilder("prompt")).RunAsync("test", history);

        var body = handler.RequestBodies[0];
        Assert.True(body.IndexOf("\"content\":\"prompt\"", StringComparison.Ordinal) < body.IndexOf("Ранее в диалоге", StringComparison.Ordinal), body);
        Assert.Contains("latest question", body);
        Assert.Contains("middle question", body);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsRunStatesThroughPublicEntryPoint()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var states = new List<AgentRunState>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.StateChanged += (_, state) => states.Add(state);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Equal([AgentRunState.Connecting, AgentRunState.Generating, AgentRunState.Completed], states);
    }

    [Fact]
    public async Task AgentOrchestrator_SendsBoundedRequestWindowAndPreservesHistory()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old", DateTimeOffset.Now),
            new(MessageRole.Assistant, "middle", DateTimeOffset.Now),
            new(MessageRole.User, "latest", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("Ранее в диалоге: old", handler.RequestBodies[0]);
        Assert.Contains("latest", handler.RequestBodies[0]);
        Assert.DoesNotContain("\"content\":\"old\"", handler.RequestBodies[0]);
        Assert.Equal(3, history.Count);
        Assert.Contains(history, message => message.Content == "old");
    }

    [Fact]
    public async Task AgentOrchestrator_SummarizesOnlyDroppedUserMessages()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "first question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "first answer", DateTimeOffset.Now),
            new(MessageRole.User, "second question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "second answer", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("Ранее в диалоге: first question", handler.RequestBodies[0]);
        Assert.Contains("second answer", handler.RequestBodies[0]);
        Assert.DoesNotContain("first answer", handler.RequestBodies[0]);
        Assert.Equal(4, history.Count);
    }

    [Fact]
    public async Task AgentOrchestrator_SummaryMentionsToolsFromDroppedMessages()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-1", "filesystem", "{}")]),
            new(MessageRole.Tool, "old result", DateTimeOffset.Now, "filesystem", ToolCallId: "call-1"),
            new(MessageRole.User, "second question", DateTimeOffset.Now),
            new(MessageRole.User, "latest question", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("Ранее в диалоге: old question", handler.RequestBodies[0]);
        Assert.Contains("Инструменты: filesystem.", handler.RequestBodies[0]);
        Assert.DoesNotContain("\"content\":\"old question\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_KeepsAssistantToolPairsAtTheWindowBoundary()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-1", "filesystem", "{}")]),
            new(MessageRole.Tool, "tool output", DateTimeOffset.Now, "filesystem", ToolCallId: "call-1"),
            new(MessageRole.User, "latest question", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("\"name\":\"filesystem\"", handler.RequestBodies[0]);
        Assert.Contains("tool output", handler.RequestBodies[0]);
        Assert.Contains("latest question", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsFailedStateWhenOllamaFails()
    {
        var handler = new StatusHandler(HttpStatusCode.ServiceUnavailable, "offline");
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var states = new List<AgentRunState>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.StateChanged += (_, state) => states.Add(state);

        await Assert.ThrowsAsync<HttpRequestException>(() => orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));

        Assert.Equal(AgentRunState.Failed, states[^1]);
    }

    [Fact]
    public async Task AgentOrchestrator_SendsOnlyEnabledTools()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history, ["filesystem"]);

        Assert.Equal("Done.", answer);
        Assert.Contains("\"name\":\"filesystem\"", handler.RequestBodies[0]);
        Assert.DoesNotContain("\"name\":\"process\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_StopsRepeatedToolCallsWithFinalAnswer()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-2\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Finished after one execution.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Finished after one execution.", answer);
        Assert.Equal(3, handler.RequestBodies.Count);
        Assert.DoesNotContain("\"tools\"", handler.RequestBodies[2]);
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesAllToolCallsFromSingleResponse()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}},{\"id\":\"call-2\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\"..\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Both tools were executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "Inspect two directories", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Both tools were executed.", answer);
        Assert.Equal(2, history.Count(message => message.Role == MessageRole.Tool && message.ToolName == "filesystem"));
        Assert.Equal(2, handler.RequestBodies.Count);
        Assert.Equal(2, handler.RequestBodies[1].Split("\"role\":\"tool\"").Length - 1);
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesToolMessagesForTheUi()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var messages = new List<ChatMessage>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.MessageAdded += (_, message) => messages.Add(message);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect this directory", DateTimeOffset.Now)]);

        Assert.Contains(messages, message => message.Role == MessageRole.Assistant && message.ToolCalls is { Count: 1 });
        Assert.Contains(messages, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem");
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesToolExecutionLifecycle()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var events = new List<ToolExecutionEvent>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.Equal([ToolExecutionStatus.Started, ToolExecutionStatus.Completed], events.Select(item => item.Status));
        Assert.Equal("filesystem", events[1].Name);
        Assert.NotNull(events[1].Duration);
        Assert.NotNull(events[1].Output);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsAwaitingApprovalBeforeExecutingProtectedTool()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-approval\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var events = new List<ToolExecutionEvent>();
        var policy = new ToolPolicy(ConfirmationRequiredTools: ["filesystem"]);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(policy: policy, approval: new RecordingApproval(true)));
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.Contains(events, execution => execution.Status == ToolExecutionStatus.AwaitingApproval);
    }

    [Fact]
    public async Task AgentOrchestrator_RequiresPlanApprovalBeforeFirstToolStep()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"plan-call\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var approval = new RecordingPlanApproval(true);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval) { PlanningMode = true };

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.NotNull(approval.Plan);
        Assert.Single(approval.Plan!.Steps);
    }

    [Fact]
    public async Task AgentOrchestrator_DoesNotExecuteRejectedPlan()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"rejected-plan\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var approval = new RecordingPlanApproval(false);
        var history = new List<ChatMessage> { new(MessageRole.User, "Inspect", DateTimeOffset.Now) };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval) { PlanningMode = true };

        await Assert.ThrowsAsync<OperationCanceledException>(() => orchestrator.RunAsync("test", history));

        Assert.Single(history);
        Assert.NotNull(approval.Plan);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAsyncPublishesLifecycleAndReturnsResult()
    {
        var events = new List<ToolExecutionEvent>();
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("unused"), new AgentTools());
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        var result = await orchestrator.RetryToolAsync(new ChatToolCall("retry-1", "process", "{}"));

        Assert.True(result.Success);
        Assert.Equal([ToolExecutionStatus.Started, ToolExecutionStatus.Completed], events.Select(x => x.Status));
        Assert.Equal("process", events[0].Name);
    }

    [Fact]
    public async Task AgentOrchestrator_CancelStepPublishesCancelledLifecycle()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(5))) { BaseAddress = new Uri("http://search/") };
        var tools = new AgentTools(http, webSearchTimeout: TimeSpan.FromSeconds(30), policy: new ToolPolicy(AllowNetwork: true));
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("unused"), tools);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<ToolExecutionEvent>();
        orchestrator.ToolExecutionChanged += (_, execution) =>
        {
            lock (events) events.Add(execution);
            if (execution.Status == ToolExecutionStatus.Started) started.TrySetResult();
        };

        var execution = orchestrator.RetryToolAsync(new ChatToolCall("cancel-1", "web_search", "{\"query\":\"slow\"}"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(orchestrator.CancelStep("cancel-1"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await execution);
        lock (events) Assert.Contains(events, item => item.Status == ToolExecutionStatus.Cancelled);
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesTypedToolArguments()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-typed\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Done.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "call-typed");
    }

    [Fact]
    public async Task AgentOrchestrator_ToolArgumentParseErrorIsReportedAndRunContinues()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"bad-call\",\"function\":{\"name\":\"filesystem\",\"arguments\":\"not-json\"}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Recovered.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Recovered.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "bad-call" && message.Content.Contains("Invalid tool arguments"));
        Assert.Equal(2, handler.RequestBodies.Count);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAndContinueUpdatesHistoryAndAsksModel()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"After retry\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "List", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("retry-1", "filesystem", "{\"path\":\".\"}")]),
            new(MessageRole.Tool, "old output", DateTimeOffset.Now, "filesystem", ToolCallId: "retry-1")
        };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());

        var answer = await orchestrator.RetryToolAndContinueAsync("test", history, new ChatToolCall("retry-1", "filesystem", "{\"path\":\".\"}"));

        Assert.Equal("After retry", answer);
        Assert.Equal(3, history.Count);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "retry-1" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Single(handler.RequestBodies);
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesContentDeltasAndMetrics()
    {
        var turn = new ChatTurn("answer", [], 10, 20, TimeSpan.FromSeconds(2));
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("answer", turn), new AgentTools());
        var deltas = new List<string>();
        var metrics = new List<AgentMetrics>();
        orchestrator.ContentDelta += (_, delta) => deltas.Add(delta);
        orchestrator.MetricsChanged += (_, value) => metrics.Add(value);

        var answer = await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now)]);

        Assert.Equal("answer", answer);
        Assert.Equal(["answer"], deltas);
        var metric = Assert.Single(metrics);
        Assert.Equal(10, metric.PromptTokens);
        Assert.Equal(20, metric.CompletionTokens);
        Assert.Equal(TimeSpan.FromSeconds(2), metric.Duration);
    }

    [Fact]
    public async Task AgentOrchestrator_RunsWithoutToolsWhenNoneEnabled()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"plain answer\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history, []);

        Assert.Equal("plain answer", answer);
        Assert.DoesNotContain("\"tools\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_RejectsPlanWhenApprovalDenied()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"fallback\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List directory", DateTimeOffset.Now) };
        var approval = new RecordingPlanApproval(false);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval);
        orchestrator.PlanningMode = true;

        var ex = await Assert.ThrowsAsync<OperationCanceledException>(() => orchestrator.RunAsync("test", history));

        Assert.NotNull(approval.Plan);
        Assert.Single(approval.Plan.Steps);
    }

    [Fact]
    public async Task AgentOrchestrator_AcceptsPlanAndContinues()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List directory", DateTimeOffset.Now) };
        var approval = new RecordingPlanApproval(true);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval);
        orchestrator.PlanningMode = true;

        var answer = await orchestrator.RunAsync("test", history);

        Assert.Equal("Executed.", answer);
        Assert.NotNull(approval.Plan);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAndContinueReplacesToolMessage()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"content\":\"Retry done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "List", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-1", "filesystem", "{\"path\":\".\"}")]),
            new(MessageRole.Tool, "old result", DateTimeOffset.Now, "filesystem", ToolCallId: "call-1")
        };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());

        var answer = await orchestrator.RetryToolAndContinueAsync("test", history, history[1].ToolCalls![0]);

        Assert.Equal("Retry done.", answer);
        // The tool message should be replaced with the new filesystem output
        var toolMessage = history.Last(m => m.Role == MessageRole.Tool);
        Assert.DoesNotContain("old result", toolMessage.Content);
        Assert.Contains("OllamaAgent", toolMessage.Content); // filesystem returns current directory listing
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesMetricsOnFinalAnswer()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"answer\"},\"done\":true,\"eval_count\":42,\"prompt_eval_count\":10}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };
        var metricsList = new List<AgentMetrics>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.MetricsChanged += (_, metrics) => metricsList.Add(metrics);

        await orchestrator.RunAsync("test", history);

        Assert.Single(metricsList);
        Assert.Equal(10, metricsList[0].PromptTokens);
        Assert.Equal(42, metricsList[0].CompletionTokens);
    }

    [Fact]
    public async Task AgentOrchestrator_HandlesMalformedJsonFromOllama()
    {
        var handler = new StubHandler("not-json-at-all");
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));
    }

    [Fact]
    public async Task AgentOrchestrator_HandlesServerErrorInStream()
    {
        var stream = "{\"error\":\"model not found\"}\n{\"done\":true}\n";
        using var client = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));
    }

    private sealed class StubSystemPromptBuilder(string prompt) : ISystemPromptBuilder
    {
        public string Build() => prompt;
    }
}
