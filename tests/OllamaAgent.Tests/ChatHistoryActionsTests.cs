using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ChatHistoryActionsTests
{
    [Fact]
    public void ChatHistoryActions_EditLastUserMessageRemovesFollowingTurn()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old", DateTimeOffset.Now),
            new(MessageRole.Assistant, "answer", DateTimeOffset.Now)
        };

        var text = ChatHistoryActions.EditLastUserMessage(history, "new prompt");

        Assert.Equal("new prompt", text);
        Assert.Equal([new ChatMessage(MessageRole.User, "new prompt", history[0].CreatedAt)], history);
    }

    [Fact]
    public void ChatHistoryActions_PrepareRegenerationKeepsPromptAndRemovesAnswer()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "prompt", DateTimeOffset.Now),
            new(MessageRole.Tool, "tool result", DateTimeOffset.Now),
            new(MessageRole.Assistant, "answer", DateTimeOffset.Now)
        };

        var text = ChatHistoryActions.PrepareRegeneration(history);

        Assert.Equal("prompt", text);
        Assert.Single(history);
        Assert.Equal(MessageRole.User, history[0].Role);
    }
}
