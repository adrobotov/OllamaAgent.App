using System.Text.Json;

namespace OllamaAgent.App;

public sealed record WorkflowEntry(string CallId, string Name, ToolExecutionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? Summary, string? Details = null);

public sealed class WorkflowJournal(string? filePath = null)
{
    private readonly List<WorkflowEntry> _entries = [];
    private readonly object _sync = new();

    public IReadOnlyList<WorkflowEntry> Entries
    {
        get { lock (_sync) return _entries.ToArray(); }
    }

    public event EventHandler<WorkflowEntry>? EntryAdded;

    public void Record(ToolExecutionEvent execution)
    {
        var entry = new WorkflowEntry(
            execution.CallId,
            execution.Name,
            execution.Status,
            execution.StartedAt,
            execution.FinishedAt,
            BuildSummary(execution),
            execution.Status == ToolExecutionStatus.Failed ? execution.Error : execution.Output);

        bool shouldFire = false;
        lock (_sync)
        {
            _entries.Add(entry);
            shouldFire = _entries.Count > 0;
        }

        Persist(entry);
        if (shouldFire) EntryAdded?.Invoke(this, entry);
    }

    private static string BuildSummary(ToolExecutionEvent execution)
    {
        var body = execution.Status == ToolExecutionStatus.Failed ? execution.Error : execution.Output;
        if (string.IsNullOrWhiteSpace(body)) return execution.Status.ToString();
        body = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return body.Length > 240 ? body[..240] + "…" : body;
    }

    private void Persist(WorkflowEntry entry)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.AppendAllText(filePath, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }
}
