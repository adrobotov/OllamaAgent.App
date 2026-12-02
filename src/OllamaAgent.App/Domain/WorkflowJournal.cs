using System.Text.Json;

namespace OllamaAgent.App;

public sealed record WorkflowEntry(string CallId, string Name, ToolExecutionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? Summary, string? Details = null);

public sealed class WorkflowJournal
{
    private const int MaxEntries = Constants.MaxWorkflowEntries;
    private readonly string? _filePath;
    private readonly List<WorkflowEntry> _entries = [];
    private readonly object _sync = new();

    public WorkflowJournal(string? filePath = null)
    {
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<WorkflowEntry> Entries
    {
        get { lock (_sync) return _entries.ToArray(); }
    }

    public event EventHandler<WorkflowEntry>? EntryAdded;

    public void Record(ToolExecutionEvent execution)
    {
        if (execution.Status is not (ToolExecutionStatus.Completed or ToolExecutionStatus.Failed or ToolExecutionStatus.Cancelled))
            return;

        var entry = new WorkflowEntry(
            execution.CallId,
            execution.Name,
            execution.Status,
            execution.StartedAt,
            execution.FinishedAt,
            BuildSummary(execution),
            execution.Status == ToolExecutionStatus.Failed ? execution.Error : execution.Output);

        lock (_sync)
        {
            _entries.Add(entry);
            if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
            Persist(entry);
        }

        EntryAdded?.Invoke(this, entry);
    }

    private void Load()
    {
        if (string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath)) return;
        try
        {
            foreach (var line in File.ReadLines(_filePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var entry = JsonSerializer.Deserialize<WorkflowEntry>(line);
                    if (entry is null) continue;
                    if (entry.Status is not (ToolExecutionStatus.Completed or ToolExecutionStatus.Failed or ToolExecutionStatus.Cancelled)) continue;
                    _entries.Add(entry);
                    if (_entries.Count > MaxEntries) _entries.RemoveAt(0);
                }
                catch (JsonException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }

    private static string BuildSummary(ToolExecutionEvent execution)
    {
        var body = execution.Status == ToolExecutionStatus.Failed ? execution.Error : execution.Output;
        if (string.IsNullOrWhiteSpace(body)) return execution.Status.ToString();
        body = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return body.Length > Constants.MaxWorkflowSummaryLength ? body[..Constants.MaxWorkflowSummaryLength] + "…" : body;
    }

    private void Persist(WorkflowEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_filePath)) return;
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.AppendAllText(_filePath, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }
}
