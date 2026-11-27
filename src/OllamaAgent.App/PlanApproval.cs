namespace OllamaAgent.App;

public sealed record AgentPlan(IReadOnlyList<ChatToolCall> Steps)
{
    public string Summary => string.Join(Environment.NewLine, Steps.Select((step, index) => $"{index + 1}. {step.Name}: {step.Arguments}"));
}

public interface IPlanApproval
{
    Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken);
}
