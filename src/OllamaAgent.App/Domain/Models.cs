using System.Text.Json;

namespace OllamaAgent.App;

public enum MessageRole { User, Assistant, Tool, System }

public sealed record ChatMessage(MessageRole Role, string Content, DateTimeOffset CreatedAt, string? ToolName = null, IReadOnlyList<ChatToolCall>? ToolCalls = null, string? ToolCallId = null);
public sealed record OllamaOptions(string Endpoint, string Model);
public sealed record ToolResult(bool Success, string Output);
public sealed record ChatToolCall(string Id, string Name, string Arguments);
public sealed record ChatTurn(string Content, IReadOnlyList<ChatToolCall> ToolCalls, int? PromptEvalCount = null, int? EvalCount = null, TimeSpan? EvalDuration = null);
public sealed record AgentMetrics(int PromptTokens, int CompletionTokens, TimeSpan? Duration);
public enum ToolExecutionStatus { Started, AwaitingApproval, Completed, Failed, Cancelled }
public sealed record ToolExecutionEvent(string CallId, string Name, string Arguments, ToolExecutionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt = null, string? Output = null, string? Error = null)
{
    public TimeSpan? Duration => FinishedAt is { } finished ? finished - StartedAt : null;
}

public static class ToolArgumentParser
{
    public static bool TryGetArgument(string arguments, out string argument, out string? error)
    {
        argument = arguments;
        error = null;
        if (string.IsNullOrWhiteSpace(arguments))
        {
            argument = "";
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(arguments);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("argument", out var value))
            {
                argument = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
            }
            else if (document.RootElement.ValueKind == JsonValueKind.String)
            {
                argument = document.RootElement.GetString() ?? "";
            }

            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid tool arguments: {ex.Message}";
            return false;
        }
    }

    public static string GetDisplayArgument(string arguments)
        => TryGetArgument(arguments, out var argument, out _) ? argument : arguments;
}
