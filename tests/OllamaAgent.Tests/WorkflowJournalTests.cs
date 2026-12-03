using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class WorkflowJournalTests
{
    [Fact]
    public void WorkflowJournal_RecordsToolLifecycleAndPersistsEntry()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            var journal = new WorkflowJournal(path);
            journal.Record(new ToolExecutionEvent("call-1", "process", "{}", ToolExecutionStatus.Completed,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, "ok"));

            Assert.Single(journal.Entries);
            Assert.Contains("call-1", File.ReadAllText(path));
            Assert.Equal("ok", journal.Entries[0].Summary);
            Assert.Equal("ok", journal.Entries[0].Details);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void WorkflowJournal_IgnoresNonTerminalEntries()
    {
        var journal = new WorkflowJournal();
        var started = new ToolExecutionEvent("call-1", "process", "{}", ToolExecutionStatus.Started, DateTimeOffset.UtcNow);

        journal.Record(started);
        journal.Record(started with { Status = ToolExecutionStatus.AwaitingApproval });

        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void WorkflowJournal_LoadsPersistedTerminalEntries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            var first = new WorkflowJournal(path);
            first.Record(new ToolExecutionEvent("call-1", "process", "{}", ToolExecutionStatus.Completed,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, "ok"));

            var second = new WorkflowJournal(path);

            Assert.Single(second.Entries);
            Assert.Equal("call-1", second.Entries[0].CallId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
