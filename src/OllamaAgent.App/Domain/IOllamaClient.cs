namespace OllamaAgent.App;

public interface IOllamaClient
{
    Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default);
    Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null);
}
