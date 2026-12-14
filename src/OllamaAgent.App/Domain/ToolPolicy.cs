namespace OllamaAgent.App;

/// <summary>One entry of the tool registry: what the model sees and where the call goes.</summary>
public sealed record ToolRegistration(string Description, Func<string, CancellationToken, Task<ToolResult>> Handler);

/// <summary>
/// Security and resource limits applied to every tool call.
/// </summary>
/// <remarks>
/// <see cref="AllowedDirectories"/> gates filesystem and git path arguments;
/// <see cref="AllowedCommandPrefixes"/> gates command and terminal;
/// <see cref="ConfirmationRequiredTools"/> forces approval before execution;
/// <see cref="EnabledTools"/> controls which tools the model can see;
/// <see cref="MaxOutputLength"/> truncates tool output to bound token usage;
/// <see cref="AllowNetwork"/> enables web_search;
/// <see cref="UnrestrictedTools"/> bypasses the git global-option check, intended for trusted projects only;
/// <see cref="RequireApprovalForMcp"/> and <see cref="AllowRemoteMcp"/> gate tools contributed by MCP servers,
/// whose names are only known at runtime and therefore cannot be listed in <see cref="EnabledTools"/>.
/// </remarks>
public sealed record ToolPolicy(
    IReadOnlyList<string>? AllowedDirectories = null,
    IReadOnlyList<string>? AllowedCommandPrefixes = null,
    IReadOnlyList<string>? ConfirmationRequiredTools = null,
    IReadOnlyList<string>? EnabledTools = null,
    int MaxOutputLength = 32_000,
    bool AllowNetwork = false,
    bool UnrestrictedTools = false,
    string? WebSearchUrl = null,
    bool RequireApprovalForMcp = true,
    bool AllowRemoteMcp = false,
    int McpToolTimeoutSeconds = Constants.DefaultMcpToolTimeoutSeconds)
{
    public IReadOnlyList<string> AllowedDirectories { get; init; } = AllowedDirectories ?? [Environment.CurrentDirectory];
    public IReadOnlyList<string> AllowedCommandPrefixes { get; init; } = AllowedCommandPrefixes ?? [];
    public IReadOnlyList<string> ConfirmationRequiredTools { get; init; } = ConfirmationRequiredTools ?? ["filesystem_write", "file_write", "build", "command", "terminal", "git_add", "git_commit", "git_push", "git_reset", "git_checkout", "project_test"];
    public IReadOnlyList<string> EnabledTools { get; init; } = EnabledTools ?? ["filesystem", "filesystem_write", "filesystem_mkdir", "file_read", "file_write", "project_analyzer", "project_docs_search", "project_test", "process", "command", "terminal", "toolchain", "build", "git_status", "git_diff", "git_log", "git_branch", "git_show", "git_add", "git_commit", "git_push", "git_reset", "git_checkout", "git", "github", "web_search"];
    public string? WorkingDirectory { get; init; }
}

public interface IToolApproval
{
    Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken);
}

public enum ToolApprovalDecision { Reject, AllowOnce, AlwaysAllow }

public interface IToolApprovalPrompt
{
    Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken);
}

/// <summary>
/// Caches "always allow" decisions so the user is not asked again for the same operation.
/// </summary>
/// <remarks>
/// High-risk operations (command, terminal, build, project_test) bypass the cache because
/// <see cref="ToolApprovalRules.AllowsAlwaysApproval"/> returns false for them, so they are approved per invocation.
/// </remarks>
public sealed class ToolApprovalPolicy(IToolApprovalPrompt prompt) : IToolApproval
{
    private readonly HashSet<string> _alwaysAllowed = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        var key = AgentTools.BuildApprovalKey(toolName, argument);
        if (_alwaysAllowed.Contains(key)) return true;

        var decision = await prompt.PromptAsync(toolName, argument, cancellationToken);
        if (decision == ToolApprovalDecision.AlwaysAllow)
        {
            // High-risk operations are approved only for the current invocation.
            if (!AgentTools.AllowsAlwaysApproval(toolName, argument)) return true;
            _alwaysAllowed.Add(key);
        }

        return decision != ToolApprovalDecision.Reject;
    }
}
