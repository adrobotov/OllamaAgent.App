namespace OllamaAgent.App;

public interface IAgentRuntimeFactory
{
    AgentRuntime Create(AgentSettings settings, Project project, IToolApproval approval, IPlanApproval planApproval);
}

public sealed class AgentRuntimeFactory(IHttpClientProvider httpClientProvider, IAppLogger logger) : IAgentRuntimeFactory
{
    public AgentRuntime Create(AgentSettings settings, Project project, IToolApproval approval, IPlanApproval planApproval)
    {
        var http = httpClientProvider.CreateClient(new Uri(settings.OllamaEndpoint), Timeout.InfiniteTimeSpan);
        var ollama = new OllamaClient(http, logger);
        var policy = settings.CreateToolPolicy() with
        {
            AllowedDirectories = [project.RootPath],
            WorkingDirectory = project.RootPath
        };
        var tools = new AgentTools(
            http: http,
            commandTimeout: TimeSpan.FromSeconds(settings.CommandTimeoutSeconds),
            policy: policy,
            approval: approval,
            logger: logger);
        var agent = new AgentOrchestrator(ollama, tools, settings.MaxHistoryMessages, planApproval, logger)
        {
            Journal = new WorkflowJournal(AppPaths.WorkflowPath(project))
        };

        logger.Info($"Agent runtime created for project '{project.Name}'", "agent");
        return new AgentRuntime(ollama, tools, agent, http);
    }
}
