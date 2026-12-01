namespace OllamaAgent.App;

public sealed class AgentRuntime : IDisposable, IAsyncDisposable
{
    private readonly HttpClient _http;

    public AgentRuntime(IOllamaClient ollama, AgentTools tools, AgentOrchestrator agent, HttpClient http)
    {
        Ollama = ollama;
        Tools = tools;
        Agent = agent;
        _http = http;
    }

    public IOllamaClient Ollama { get; }
    public AgentTools Tools { get; }
    public AgentOrchestrator Agent { get; }

    public void Dispose()
    {
        Tools.Dispose();
        _http.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
