namespace OllamaAgent.App;

/// <summary>
/// Contributes the instruction block that is sent with every model request but is never stored in a
/// conversation.
/// </summary>
/// <remarks>
/// The block is rebuilt on each request because what it describes is runtime state: which skills are
/// available, which MCP servers are connected. Persisting it would freeze that state into the transcript
/// and replay a stale description after the user has changed the configuration.
/// </remarks>
public interface ISystemPromptBuilder
{
    /// <summary>
    /// The instruction block, or an empty string when there is nothing to add. Only whitespace is treated as
    /// "nothing": a builder that returns text must keep it short, since it is prepended to every request.
    /// </summary>
    string Build();
}
