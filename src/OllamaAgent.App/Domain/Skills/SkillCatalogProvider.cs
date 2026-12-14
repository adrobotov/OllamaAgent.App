namespace OllamaAgent.App;

/// <summary>
/// Holds the current skill catalog and rescans it on demand.
/// </summary>
/// <remarks>
/// The catalog is a singleton because both the system prompt and the skill tool read it, and they must agree
/// on what is available. The scan itself is cheap (frontmatter only) and happens when the project opens or the
/// user asks for a refresh, never on a model turn.
/// </remarks>
public sealed class SkillCatalogProvider
{
    private readonly IAppLogger _logger;
    private SkillCatalog _current = SkillCatalog.Empty;

    public SkillCatalogProvider(IAppLogger? logger = null) => _logger = logger ?? NullAppLogger.Instance;

    /// <summary>The catalog from the last scan; empty before the first one.</summary>
    public SkillCatalog Current => _current;

    /// <summary>Raised after every successful scan so the UI can refresh its list.</summary>
    public event EventHandler? Changed;

    /// <summary>Scans the roots in priority order and publishes the result.</summary>
    public SkillCatalog Refresh(IEnumerable<SkillRoot> roots, IEnumerable<string>? disabled = null)
    {
        _current = SkillCatalog.Load(roots, disabled);
        foreach (var error in _current.Errors)
            _logger.Warning($"Skill '{error.Path}' skipped: {error.Message}", "skills");
        Changed?.Invoke(this, EventArgs.Empty);
        return _current;
    }

    /// <summary>Switches skills off without rescanning, so the prompt index shrinks on the next request.</summary>
    public SkillCatalog Disable(IEnumerable<string> disabled)
    {
        _current = _current.WithDisabled(disabled);
        Changed?.Invoke(this, EventArgs.Empty);
        return _current;
    }
}
