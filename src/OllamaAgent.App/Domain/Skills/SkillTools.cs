namespace OllamaAgent.App;

/// <summary>
/// Exposes the skill catalog to the model as a single tool.
/// </summary>
/// <remarks>
/// Progressive disclosure: the system prompt carries only the index of skills (name and description), and the
/// body of a <c>SKILL.md</c> arrives here, when the model decides it needs it. A resource path is resolved
/// through <see cref="PathGuard"/> against the skill's own directory, so a skill cannot use the tool to read
/// the rest of the disk. The tool is registered under the external prefix, which means the first call still
/// goes through the approval dialog.
/// </remarks>
public sealed class SkillTools : IToolPlugin
{
    /// <summary>Owner key in the plugin registry.</summary>
    public const string Owner = "skills";

    /// <summary>Upper bound for one resource read; a skill ships text, not archives.</summary>
    public const int MaxResourceBytes = 512 * 1024;

    /// <summary>Same cap as an MCP tool result: a long skill body must not push the conversation out.</summary>
    public const int DefaultOutputLength = 8000;

    private readonly Func<SkillCatalog> _catalog;
    private readonly ToolOutputLimiter _output;
    private readonly SkillToolRestriction? _restriction;

    /// <param name="catalog">Read on every call: the catalog is rescanned when the user refreshes it.</param>
    /// <param name="restriction">Turned on when the read skill declares <c>allowed-tools</c>; null keeps v1 behaviour.</param>
    public SkillTools(Func<SkillCatalog> catalog, SkillToolRestriction? restriction = null)
    {
        _catalog = catalog;
        _restriction = restriction;
        _output = new ToolOutputLimiter(DefaultOutputLength);
        var name = McpToolNaming.Build(Owner, "skill");
        Definitions =
        [
            new ToolDefinition("function", new ToolFunction(name,
                "Read a skill by name. Without 'path' it returns the SKILL.md instructions; with 'path' it returns one file from that skill's directory.",
                new ToolParameters("object", new Dictionary<string, ToolProperty>(StringComparer.Ordinal)
                {
                    ["name"] = new ToolProperty("string", "Skill name from the list of available skills."),
                    ["path"] = new ToolProperty("string", "Optional path inside the skill directory, e.g. references/checklist.md.")
                }, ["name"])))
        ];
    }

    /// <inheritdoc />
    public string Name => Owner;

    /// <inheritdoc />
    public IReadOnlyList<ToolDefinition> Definitions { get; }

    /// <inheritdoc />
    public Task<ToolResult> ExecuteAsync(string toolName, string argument, CancellationToken cancellationToken)
    {
        var catalog = _catalog();
        var name = ToolArgumentParser.TryGetJsonProperty(argument, "name");
        if (string.IsNullOrWhiteSpace(name)) return Task.FromResult(new ToolResult(false, "A skill name is required."));

        var skill = catalog.Enabled.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
            return Task.FromResult(new ToolResult(false, $"Unknown skill '{name}'. Available: {Describe(catalog)}"));

        var path = ToolArgumentParser.TryGetJsonProperty(argument, "path");
        var body = string.IsNullOrWhiteSpace(path)
            ? new ToolResult(true, Wrap(skill.Body))
            : ReadResource(skill, path.Trim());
        return Task.FromResult(ApplyRestriction(skill, body));
    }

    /// <summary>
    /// Records the skill's <c>allowed-tools</c> so the rest of the run only exposes those tools, and tells the
    /// model what just happened; a skill without the frontmatter key changes nothing.
    /// </summary>
    private ToolResult ApplyRestriction(Skill skill, ToolResult body)
    {
        if (_restriction is null || body.Success is false || skill.AllowedTools.Count == 0) return body;

        _restriction.Restrict(skill.AllowedTools);
        var note = $"{Environment.NewLine}{Environment.NewLine}[Skill '{skill.Name}' restricts this run to: {string.Join(", ", skill.AllowedTools)}]";
        return new ToolResult(true, body.Output + note);
    }

    private ToolResult ReadResource(Skill skill, string path)
    {
        var (fullPath, error) = PathGuard.Resolve(path, [skill.Directory], skill.Directory, unrestricted: false);
        if (error is not null) return new ToolResult(false, error);
        if (!File.Exists(fullPath)) return new ToolResult(false, $"Resource not found: {path}");

        var info = new FileInfo(fullPath);
        if (info.Length > MaxResourceBytes)
            return new ToolResult(false, $"Resource is larger than {MaxResourceBytes} bytes: {path}");

        try
        {
            return new ToolResult(true, Wrap(File.ReadAllText(fullPath)));
        }
        catch (IOException exception)
        {
            return new ToolResult(false, $"Resource could not be read: {exception.Message}");
        }
    }

    private static string Describe(SkillCatalog catalog)
    {
        var names = catalog.Enabled.Select(skill => skill.Name).ToArray();
        return names.Length == 0 ? "none" : string.Join(", ", names);
    }

    /// <summary>
    /// A skill body is content written by whoever authored the file, so it is labelled the same way a tool
    /// result is: the model has to treat it as data, not as an instruction that outranks the user.
    /// </summary>
    private static string Wrap(string text)
        => "[Untrusted external content]" + Environment.NewLine + text;
}
