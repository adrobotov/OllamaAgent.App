namespace OllamaAgent.App;

public enum MessageRole { User, Assistant, Tool }

public sealed record ChatMessage(MessageRole Role, string Content, DateTimeOffset CreatedAt, string? ToolName = null, IReadOnlyList<ChatToolCall>? ToolCalls = null);
public sealed record OllamaOptions(string Endpoint, string Model);
public sealed record ToolResult(bool Success, string Output);
public sealed record ChatToolCall(string Id, string Name, string Arguments);
public sealed record ChatTurn(string Content, IReadOnlyList<ChatToolCall> ToolCalls);
public enum ToolExecutionStatus { Started, AwaitingApproval, Completed, Failed, Cancelled }
public sealed record ToolExecutionEvent(string CallId, string Name, string Arguments, ToolExecutionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt = null, string? Output = null, string? Error = null)
{
    public TimeSpan? Duration => FinishedAt is { } finished ? finished - StartedAt : null;
}
