using static OllamaAgent.App.ShellArgumentParser;
using static OllamaAgent.App.ToolArgumentParser;

namespace OllamaAgent.App;

/// <summary>
/// Decides what a tool call means for the approval UI: how to label it, which cached key it belongs to,
/// whether it needs approval at all and whether "always allow" is safe for it.
/// </summary>
/// <remarks>
/// The four decisions read the same argument shapes and the same git classification, so they live
/// together: a change to how a git operation is recognised has to move the label, the cache key and the
/// approval verdict at once, or the user approves one operation and the cache remembers another.
/// </remarks>
public static class ToolApprovalRules
{
    /// <summary>Short human-readable description shown in the approval dialog.</summary>
    public static string BuildToolPreview(string name, string argument)
    {
        // External tools are checked first: their names are arbitrary, and a server is free to call a tool
        // "git__status", which would otherwise match the git prefix rules below.
        if (McpToolNaming.IsExternalTool(name))
            return $"MCP: {name}{Environment.NewLine}Argument: {argument.Trim()}";

        var display = name.ToLowerInvariant() switch
        {
            "command" or "terminal" => GetStructuredArgument(argument, "command"),
            "web_search" => GetStructuredArgument(argument, "query"),
            _ when name.StartsWith("git_", StringComparison.OrdinalIgnoreCase)
                || name.Equals("git", StringComparison.OrdinalIgnoreCase)
                || name.Equals("github", StringComparison.OrdinalIgnoreCase) => GetStructuredArgument(argument, "arguments"),
            _ => argument
        };
        var trimmed = display.Trim();
        var gitCommand = name.ToLowerInvariant() switch
        {
            "git_status" => "git status",
            "git_diff" => "git diff",
            "git_log" => "git log",
            "git_branch" => "git branch",
            "git_show" => "git show",
            "git_add" => "git add",
            "git_commit" => "git commit",
            "git_push" => "git push",
            "git_reset" => "git reset",
            "git_checkout" => "git checkout",
            "git" or "github" => "git",
            "project_test" => "dotnet test",
            _ => null
        };
        return gitCommand is null
            ? $"Tool: {name}{Environment.NewLine}Argument: {trimmed}"
            : $"Command: {gitCommand}{(trimmed.Length == 0 ? "" : " " + trimmed)}";
    }

    /// <summary>
    /// True when the call must be confirmed: either the tool is on the confirmation list, or the git
    /// arguments turn an otherwise read-only git tool into a write, or the tool belongs to an MCP server
    /// and <paramref name="requireApprovalForExternalTools"/> is set (the default).
    /// </summary>
    public static bool RequiresApproval(string name, string argument, IReadOnlyList<string> confirmationRequiredTools, bool requireApprovalForExternalTools = true)
    {
        if (confirmationRequiredTools.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (requireApprovalForExternalTools && McpToolNaming.IsExternalTool(name)) return true;

        if (name.Equals("git", StringComparison.OrdinalIgnoreCase) || name.Equals("github", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            var operation = GitCommandPolicy.GetOperation(tokens);
            return operation.Subcommand is not null && GitCommandPolicy.IsWriteOperation(operation.Subcommand, operation.Arguments);
        }

        if (name.StartsWith("git_", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            if (GitCommandPolicy.ContainsOutputOption(tokens)) return true;
            if (name.Equals("git_branch", StringComparison.OrdinalIgnoreCase)) return GitCommandPolicy.IsBranchWrite(tokens);
            return false;
        }

        return false;
    }

    /// <summary>
    /// Identity of the operation for the "always allow" cache. Deliberately coarser than the raw
    /// argument: a bare executable is pointless to cache, so command keys keep the full command line.
    /// </summary>
    public static string BuildApprovalKey(string toolName, string argument)
    {
        var name = toolName.Trim().ToLowerInvariant();
        // A server's tool list changes between runs, so the grant is scoped to the server rather than to a
        // single tool: the user trusts "this MCP server", not a name it may drop tomorrow.
        if (McpToolNaming.IsExternalTool(name)) return "mcp " + McpToolNaming.ServerKey(name);

        if (name is "git" or "github")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            var subcommand = tokens is null ? null : GitCommandPolicy.GetOperation(tokens).Subcommand;
            return subcommand is null ? "git" : "git " + subcommand.ToLowerInvariant();
        }

        if (name.StartsWith("git_", StringComparison.Ordinal)) return name;

        if (name is "command" or "terminal")
        {
            var command = GetStructuredArgument(argument, "command");
            return name + " " + NormalizeKey(command);
        }

        if (name is "build")
            return "build " + (TryGetJsonProperty(argument, "tool")?.ToLowerInvariant() ?? "");

        if (name is "file_write" or "filesystem_write" or "file_read" or "filesystem" or "project_test")
        {
            var path = TryGetJsonProperty(argument, "path") ?? GetStructuredArgument(argument, "path");
            return name + " " + NormalizeKey(path);
        }

        return name + " " + NormalizeKey(argument);
    }

    /// <summary>
    /// False for anything that can run arbitrary code or mutate the repository, so the user is asked
    /// on every invocation rather than once. External tools are the exception: their cache key names the
    /// server, so "always allow" grants trust to that one server and not to an individual tool name.
    /// </summary>
    public static bool AllowsAlwaysApproval(string toolName, string argument)
    {
        var name = toolName.Trim().ToLowerInvariant();
        if (McpToolNaming.IsExternalTool(name)) return true;
        if (name is "command" or "terminal" or "build" or "project_test") return false;

        if (name is "git" or "github")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is null) return false;
            var operation = GitCommandPolicy.GetOperation(tokens);
            return operation.Subcommand is not null && !GitCommandPolicy.IsWriteOperation(operation.Subcommand, operation.Arguments);
        }

        if (name is "git_add" or "git_commit" or "git_push" or "git_reset" or "git_checkout") return false;

        if (name.StartsWith("git_", StringComparison.Ordinal))
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            if (tokens is not null && GitCommandPolicy.ContainsOutputOption(tokens)) return false;
        }

        if (name == "git_branch")
        {
            var tokens = TryParseArguments(GetStructuredArgument(argument, "arguments"));
            return tokens is null || !GitCommandPolicy.IsBranchWrite(tokens);
        }

        return true;
    }

    private static string NormalizeKey(string value)
        => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
}
