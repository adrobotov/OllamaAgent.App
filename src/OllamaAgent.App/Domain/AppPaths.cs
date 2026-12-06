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

    public static string LogPath => Path.Combine(ApplicationDirectory, "logs", "app.ndjson");

    public static string WorkflowPath(Project project)
        => Path.Combine(project.ConversationDirectory(ApplicationDirectory), "workflow.ndjson");

    public static string DocsIndexPath(Project project)
        => Path.Combine(project.ConversationDirectory(ApplicationDirectory), "docs-index.db");
}
