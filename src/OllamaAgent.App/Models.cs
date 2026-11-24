namespace OllamaAgent.App;

public enum MessageRole { User, Assistant, Tool }

public sealed record ChatMessage(MessageRole Role, string Content, DateTimeOffset CreatedAt, string? ToolName = null, IReadOnlyList<ChatToolCall>? ToolCalls = null);
public sealed record OllamaOptions(string Endpoint, string Model);
public sealed record ToolResult(bool Success, string Output);
public sealed record ChatToolCall(string Id, string Name, string Arguments);
public sealed record ChatTurn(string Content, IReadOnlyList<ChatToolCall> ToolCalls);
