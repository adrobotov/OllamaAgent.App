namespace OllamaAgent.App;

/// <summary>
/// Binds <see cref="PathGuard"/> to the directories a <see cref="ToolPolicy"/> allows, so every tool
/// family resolves paths the same way.
/// </summary>
/// <remarks>
/// A single owner for this matters: filesystem, git output redirection and project_test all have to agree
/// on what "inside the allowed directories" means, otherwise one tool can write where another is refused.
/// </remarks>
internal sealed class ToolPathPolicy(ToolPolicy policy)
{
    /// <summary>Resolves a tool-supplied path, returning either the full path or the rejection reason.</summary>
    public (string FullPath, string? Error) Resolve(string value)
        => PathGuard.Resolve(value, policy.AllowedDirectories, policy.WorkingDirectory, policy.UnrestrictedTools);

    /// <summary>The rejection reason only, shaped for the validators that report a message or null.</summary>
    public string? Check(string value) => Resolve(value).Error;
}
