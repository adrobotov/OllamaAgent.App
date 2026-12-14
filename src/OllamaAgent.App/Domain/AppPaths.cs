namespace OllamaAgent.App;

public static class AppPaths
{
    /// <summary>
    /// Tests point this at a throwaway directory: the acceptance suite drives the real view model, whose
    /// initialize and shutdown paths write settings and session, so an unrooted run would edit the
    /// developer's own working state.
    /// </summary>
    private const string AppDataOverrideVariable = "OLLAMA_AGENT_APPDATA";

    public static string ApplicationDirectory =>
        Environment.GetEnvironmentVariable(AppDataOverrideVariable) is { Length: > 0 } root
            ? root
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OllamaAgent");

    public static string SettingsPath => Path.Combine(ApplicationDirectory, "settings.json");

    public static string SessionPath => Path.Combine(ApplicationDirectory, "session.json");

    public static string ProjectsPath => Path.Combine(ApplicationDirectory, "projects.json");

    /// <summary>Application-wide MCP server configuration.</summary>
    public static string McpConfigPath => Path.Combine(ApplicationDirectory, "mcp.json");

    /// <summary>
    /// MCP server configuration of one project. A project entry replaces the global one with the same name,
    /// so a repository can pin the servers it needs without editing the user's global file.
    /// </summary>
    public static string ProjectMcpConfigPath(Project project)
        => Path.Combine(project.RootPath, ".ollama-agent", "mcp.json");

    /// <summary>Application-wide skills directory, scanned before project skills.</summary>
    public static string SkillsDirectory => Path.Combine(ApplicationDirectory, "skills");

    /// <summary>Skills that belong to one project; a name here overrides a global skill.</summary>
    public static string ProjectSkillsDirectory(Project project)
        => Path.Combine(project.RootPath, ".ollama-agent", "skills");

    public static string LogPath => Path.Combine(ApplicationDirectory, "logs", "app.ndjson");

    public static string WorkflowPath(Project project)
        => Path.Combine(project.ConversationDirectory(ApplicationDirectory), "workflow.ndjson");

    public static string DocsIndexPath(Project project)
        => Path.Combine(project.ConversationDirectory(ApplicationDirectory), "docs-index.db");
}
