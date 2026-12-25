namespace OllamaAgent.App;

public interface IOllamaClient
{
    Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default);
    Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null, GenerationOptions? options = null);
    Task<ModelDetails> GetModelInfoAsync(string model, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RunningModel>> GetRunningModelsAsync(CancellationToken cancellationToken = default);
    Task UnloadModelAsync(string model, CancellationToken cancellationToken = default);
}
