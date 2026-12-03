using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class ConversationViewModelTests
{
    /// <summary>
    /// Reset is the only behaviour the view model owns: it must invalidate any load already in flight
    /// (LoadVersion), point at the new file and clear the messages, while keeping the History instance
    /// that the view and the orchestrator already hold a reference to.
    /// </summary>
    [Fact]
    public void ResetStartsFreshConversationAndInvalidatesLoadsInFlight()
    {
        var conversation = new ConversationViewModel
        {
            ConversationFilePath = @"C:\conversations\old.json",
            Title = "Old title",
            CreatedAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };
        var history = conversation.History;
        conversation.History.Add(new ChatMessage(MessageRole.User, "stale", DateTimeOffset.Now));
        var versionBeforeReset = conversation.LoadVersion;

        conversation.Reset(@"C:\conversations\new.json");

        Assert.Same(history, conversation.History);
        Assert.Empty(conversation.History);
        Assert.Equal(@"C:\conversations\new.json", conversation.ConversationFilePath);
        Assert.Null(conversation.Title);
        Assert.True(conversation.CreatedAt > new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(versionBeforeReset + 1, conversation.LoadVersion);
    }
}
