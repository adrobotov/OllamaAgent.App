namespace OllamaAgent.App;

/// <summary>
/// Limits which tools the model may call while a skill is in use, as declared by the skill's
/// <c>allowed-tools</c> frontmatter.
/// </summary>
/// <remarks>
/// The restriction is scoped to one run: <see cref="AgentOrchestrator"/> resets it before every run, so a
/// skill cannot keep a narrower tool list alive after the conversation moved on. Names in the list are matched
/// either exactly or by the suffix after the last <c>__</c>, so an author may write <c>echo</c> for a tool the
/// server exposes as <c>srv__echo</c>. An empty list means "no restriction", which keeps skills that do not
/// declare <c>allowed-tools</c> behaving exactly as before.
/// </remarks>
public sealed class SkillToolRestriction
{
    private readonly object _gate = new();
    private IReadOnlyList<string>? _allowed;

    /// <summary>The active list, or null when nothing restricts the tools.</summary>
    public IReadOnlyList<string>? Active
    {
        get { lock (_gate) return _allowed; }
    }

    /// <summary>True when a skill is currently limiting the tools.</summary>
    public bool IsActive
    {
        get { lock (_gate) return _allowed is not null; }
    }

    /// <summary>Turns the restriction on. An empty list is treated as "no restriction".</summary>
    public void Restrict(IReadOnlyList<string> allowedTools)
    {
        var copy = allowedTools
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        lock (_gate) _allowed = copy.Length == 0 ? null : copy;
    }

    /// <summary>Turns the restriction off; the next run starts unrestricted.</summary>
    public void Reset()
    {
        lock (_gate) _allowed = null;
    }

    /// <summary>
    /// Whether <paramref name="toolName"/> may be called. An exact match wins; otherwise the part after the
    /// last <c>__</c> is matched, so a short name in the list still covers a prefixed server tool.
    /// </summary>
    public bool Allows(string toolName)
    {
        lock (_gate)
        {
            if (_allowed is null) return true;
            if (_allowed.Contains(toolName, StringComparer.OrdinalIgnoreCase)) return true;
            var separator = toolName.LastIndexOf("__", StringComparison.Ordinal);
            return separator >= 0 && _allowed.Contains(toolName[(separator + 2)..], StringComparer.OrdinalIgnoreCase);
        }
    }
}
