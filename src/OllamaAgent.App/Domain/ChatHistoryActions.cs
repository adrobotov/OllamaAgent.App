namespace OllamaAgent.App;

public static class ChatHistoryActions
{
    public static string EditLastUserMessage(IList<ChatMessage> history, string replacement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replacement);
        var index = LastIndexOfRole(history, MessageRole.User);
        if (index < 0) throw new InvalidOperationException("The conversation has no user message.");
        history[index] = history[index] with { Content = replacement.Trim(), CreatedAt = DateTimeOffset.Now };
        while (history.Count > index + 1) history.RemoveAt(history.Count - 1);
        return history[index].Content;
    }

    public static string PrepareRegeneration(IList<ChatMessage> history)
    {
        var index = LastIndexOfRole(history, MessageRole.User);
        if (index < 0) throw new InvalidOperationException("The conversation has no user message.");
        while (history.Count > index + 1) history.RemoveAt(history.Count - 1);
        return history[index].Content;
    }

    private static int LastIndexOfRole(IList<ChatMessage> history, MessageRole role)
    {
        for (var index = history.Count - 1; index >= 0; index--)
            if (history[index].Role == role) return index;
        return -1;
    }
}
