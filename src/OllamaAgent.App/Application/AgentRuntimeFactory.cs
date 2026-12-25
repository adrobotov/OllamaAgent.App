namespace OllamaAgent.App;

public interface IAgentRuntimeFactory
{
    AgentRuntime Create(AgentSettings settings, Project project, IToolApproval approval, IPlanApproval planApproval);
}

public sealed class AgentRuntimeFactory(
    IHttpClientProvider httpClientProvider,
    IAppLogger logger,
    McpToolBridge? mcpBridge = null,
    SkillCatalogProvider? skills = null,
    ISystemPromptBuilder? systemPromptBuilder = null) : IAgentRuntimeFactory
{
    public AgentRuntime Create(AgentSettings settings, Project project, IToolApproval approval, IPlanApproval planApproval)
    {
        // Bounded wall-clock limit replaces the previous infinite timeout; hung connections are
        // also caught earlier by the per-stage transport timeouts in HttpClientProvider.
        var http = httpClientProvider.CreateClient(new Uri(settings.OllamaEndpoint), Constants.ChatRequestTimeout);
        var ollama = new OllamaClient(http, logger);
        var policy = settings.CreateToolPolicy() with
        {
            AllowedDirectories = [project.RootPath],
            WorkingDirectory = project.RootPath
        };

        // One restriction instance per runtime: the skill tool turns it on, AgentTools enforces it, and the
        // orchestrator resets it at the start of every run.
        var skillRestriction = new SkillToolRestriction();
        var tools = new AgentTools(
            http: http,
            commandTimeout: TimeSpan.FromSeconds(settings.CommandTimeoutSeconds),
            policy: policy,
            approval: approval,
            logger: logger,
            docsIndex: TryCreateDocsIndex(project),
            skillRestriction: skillRestriction);

        // MCP tools are dynamic: the registry receives whatever the host currently exposes and the view model
        // re-registers the list when a server reconnects.
        if (mcpBridge?.Plugins is { Count: > 0 } plugins) tools.AddPlugins(plugins);

        // The skill tool reads the catalog on every call, so a rescan is visible without rebuilding the runtime.
        if (skills is not null) tools.AddPlugins([new SkillTools(() => skills.Current, skillRestriction)]);

        var agent = new AgentOrchestrator(ollama, tools, settings.MaxHistoryMessages, planApproval, logger, systemPromptBuilder, settings.CreateGenerationOptions(), settings.SystemPrompt)
        {
            Journal = new WorkflowJournal(AppPaths.WorkflowPath(project))
        };

        logger.Info($"Agent runtime created for project '{project.Name}'", "agent");
        return new AgentRuntime(ollama, tools, agent, http);
    }

    /// <summary>
    /// Opens the per-project FTS5 documentation index. A corrupt database or a missing SQLite native library
    /// must not stop the runtime: <c>project_docs_search</c> falls back to a linear scan when the index is null.
    /// </summary>
    private DocumentationIndex? TryCreateDocsIndex(Project project)
    {
        try { return new DocumentationIndex(AppPaths.DocsIndexPath(project)); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            logger.Warning($"Documentation index unavailable for project '{project.Name}', using linear scan: {ex.Message}", "agent");
            return null;
        }
    }
}
