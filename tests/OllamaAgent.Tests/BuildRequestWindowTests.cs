using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// Regression tests for the request window built by <see cref="AgentOrchestrator"/>. Trimming a long
/// history must never split an assistant turn that asked for tools from the tool answers that follow it:
/// strict Ollama-compatible servers reject a request that carries only one half of the pair.
/// </summary>
public sealed class BuildRequestWindowTests
{
    [Fact]
    public async Task WindowWalksBackToTheAssistantTurnInsteadOfDroppingItsToolAnswer()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old question one", DateTimeOffset.Now),
            new(MessageRole.Assistant, "assistant answer one", DateTimeOffset.Now),
            new(MessageRole.User, "old question two", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-pair", "process", "{}")]),
            new(MessageRole.Tool, "process listing output", DateTimeOffset.Now, "process", ToolCallId: "call-pair"),
            new(MessageRole.User, "latest question", DateTimeOffset.Now)
        };
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"short\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        // The boundary falls on the tool answer; the window must expand backwards to keep the pair together.
        var body = handler.RequestBodies[0];
        Assert.Contains("call-pair", body);
        Assert.Contains("process listing output", body);
        Assert.Contains("latest question", body);
    }

    [Fact]
    public async Task WindowKeepsEveryToolAnswerPairedWhenTheTailIsOneExchange()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old question one", DateTimeOffset.Now),
            new(MessageRole.Assistant, "assistant answer one", DateTimeOffset.Now),
            new(MessageRole.User, "old question two", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-tail", "process", "{}")]),
            new(MessageRole.Tool, "first tool answer", DateTimeOffset.Now, "process", ToolCallId: "call-tail"),
            new(MessageRole.Tool, "second tool answer", DateTimeOffset.Now, "process", ToolCallId: "call-tail")
        };
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"short\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        var body = handler.RequestBodies[0];
        Assert.Contains("call-tail", body);
        Assert.Contains("first tool answer", body);
        Assert.Contains("second tool answer", body);
    }

    [Fact]
    public async Task WindowSummarizesOnlyTheDroppedTurnsAndKeepsTheBoundarySafe()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "dropped question one", DateTimeOffset.Now),
            new(MessageRole.Assistant, "dropped assistant answer", DateTimeOffset.Now),
            new(MessageRole.User, "dropped question two", DateTimeOffset.Now),
            new(MessageRole.Assistant, "kept assistant answer", DateTimeOffset.Now),
            new(MessageRole.User, "latest question", DateTimeOffset.Now)
        };
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"short\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        var body = handler.RequestBodies[0];
        Assert.Contains("Ранее в диалоге: dropped question one | dropped question two", body);
        Assert.Contains("kept assistant answer", body);
        Assert.DoesNotContain("dropped assistant answer", body);
    }

    [Fact]
    public async Task WindowSendsTheWholeHistoryAndNoSummaryWhenItFits()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "first question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "first answer", DateTimeOffset.Now),
            new(MessageRole.User, "second question", DateTimeOffset.Now)
        };
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"short\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 100).RunAsync("test", history);

        var body = handler.RequestBodies[0];
        Assert.Contains("first question", body);
        Assert.Contains("first answer", body);
        Assert.DoesNotContain("Ранее в диалоге", body);
    }

    [Fact]
    public async Task WindowNeverSendsAnEmptyConversation()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "only question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "only answer", DateTimeOffset.Now)
        };
        var handler = new QueueHandler(new Queue<string>(["{\"message\":{\"content\":\"short\"},\"done\":true}\n"]));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        // maxHistoryMessages is clamped to Constants.MinimumHistoryMessages, so the request always carries
        // at least that many turns plus whatever summary replaces the rest.
        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 1).RunAsync("test", history);

        var body = handler.RequestBodies[0];
        Assert.Contains("only question", body);
        Assert.Contains("only answer", body);
    }
}
