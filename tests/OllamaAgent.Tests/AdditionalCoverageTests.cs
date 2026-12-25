using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AdditionalCoverageTests
{
    [Fact]
    public void GitCommandPolicy_GetOperation_WalksTokens()
    {
        var (sub, args) = GitCommandPolicy.GetOperation(["-C", "/repo", "status"]);
        Assert.Equal("status", sub);
        Assert.Empty(args);

        var (sub2, args2) = GitCommandPolicy.GetOperation(["--git-dir", "/repo", "log", "--oneline"]);
        Assert.Equal("log", sub2);
        Assert.Equal(["--oneline"], args2);

        var (sub3, args3) = GitCommandPolicy.GetOperation(["--", "push", "origin"]);
        Assert.Equal("push", sub3);
        Assert.Equal(["origin"], args3);

        var (sub4, args4) = GitCommandPolicy.GetOperation([]);
        Assert.Null(sub4);
        Assert.Empty(args4);
    }

    [Fact]
    public void GitCommandPolicy_IsSubcommandAllowed()
    {
        Assert.True(GitCommandPolicy.IsSubcommandAllowed("status"));
        Assert.True(GitCommandPolicy.IsSubcommandAllowed("log"));
        Assert.False(GitCommandPolicy.IsSubcommandAllowed("unknown-command"));
    }

    [Fact]
    public void GitCommandPolicy_IsWriteOperation_Branch()
    {
        Assert.True(GitCommandPolicy.IsWriteOperation("branch", ["-d", "old"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("branch", ["-m", "new"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("branch", ["feature-branch"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("branch", ["-a"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("branch", ["--list"]));
    }

    [Fact]
    public void GitCommandPolicy_IsWriteOperation_Tag()
    {
        Assert.True(GitCommandPolicy.IsWriteOperation("tag", ["-d", "v1"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("tag", ["-a", "v1"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("tag", ["v1"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("tag", ["-l"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("tag", []));
    }

    [Fact]
    public void GitCommandPolicy_IsWriteOperation_Remote()
    {
        Assert.True(GitCommandPolicy.IsWriteOperation("remote", ["add", "origin", "url"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("remote", ["remove", "origin"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("remote", ["-v"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("remote", []));
    }

    [Fact]
    public void GitCommandPolicy_IsWriteOperation_Config()
    {
        Assert.True(GitCommandPolicy.IsWriteOperation("config", ["--unset", "key"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("config", ["--add", "key", "value"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("config", ["key", "value"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("config", ["--get", "key"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("config", ["--list"]));
    }

    [Fact]
    public void GitCommandPolicy_IsWriteOperation_OtherSubcommands()
    {
        Assert.True(GitCommandPolicy.IsWriteOperation("stash", ["pop"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("worktree", ["add", "path"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("submodule", ["update"]));
        Assert.True(GitCommandPolicy.IsWriteOperation("reflog", ["expire"]));
        Assert.False(GitCommandPolicy.IsWriteOperation("reflog", ["show"]));
    }

    [Fact]
    public void GitCommandPolicy_ContainsOutputOption()
    {
        Assert.True(GitCommandPolicy.ContainsOutputOption(["--output=file"]));
        Assert.True(GitCommandPolicy.ContainsOutputOption(["--output", "file"]));
        Assert.False(GitCommandPolicy.ContainsOutputOption(["--other"]));
    }

    [Fact]
    public void GitCommandPolicy_FindForbiddenOption()
    {
        Assert.Null(GitCommandPolicy.FindForbiddenOption(["status"]));
        Assert.NotNull(GitCommandPolicy.FindForbiddenOption(["--exec-path=/bin"]));
        Assert.NotNull(GitCommandPolicy.FindForbiddenOption(["-c", "key=value"]));
        Assert.NotNull(GitCommandPolicy.FindForbiddenOption(["--config-env=x"]));
        Assert.Null(GitCommandPolicy.FindForbiddenOption(["--", "--exec-path"]));
    }

    [Fact]
    public void GitCommandPolicy_BuildArguments_DiffLike()
    {
        var args = GitCommandPolicy.BuildArguments(["--", "file.txt"], "diff");
        Assert.Equal("-c", args[0]);
        Assert.Contains("--no-ext-diff", args);
        Assert.Contains("--no-textconv", args);

        var args2 = GitCommandPolicy.BuildArguments(["file.txt"], "log");
        Assert.Contains("--no-ext-diff", args2);
        Assert.Contains("--no-textconv", args2);

        var args3 = GitCommandPolicy.BuildArguments(["status"], null);
        Assert.DoesNotContain("--no-ext-diff", args3);
    }

    [Fact]
    public void GitCommandPolicy_ValidateOutputOptions()
    {
        string? CheckPath(string path) => path.StartsWith("/allowed") ? null : "outside allowed";
        Assert.Null(GitCommandPolicy.ValidateOutputOptions(["--output", "/allowed/file"], CheckPath));
        Assert.Null(GitCommandPolicy.ValidateOutputOptions(["--output=/allowed/file"], CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateOutputOptions(["--output", "/outside/file"], CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateOutputOptions(["--output"], CheckPath));
    }

    [Fact]
    public void GitCommandPolicy_ValidateGlobalOptions()
    {
        string? CheckPath(string path) => path.StartsWith("/allowed") ? null : "outside allowed";
        Assert.Null(GitCommandPolicy.ValidateGlobalOptions(["-C", "/allowed/repo", "status"], false, CheckPath));
        Assert.Null(GitCommandPolicy.ValidateGlobalOptions(["--git-dir=/allowed/repo", "status"], false, CheckPath));
        Assert.Null(GitCommandPolicy.ValidateGlobalOptions(["--work-tree=/allowed", "status"], false, CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateGlobalOptions(["-C", "/outside/repo", "status"], false, CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateGlobalOptions(["--git-dir=/outside", "status"], false, CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateGlobalOptions(["--config-env=x", "status"], false, CheckPath));
        Assert.NotNull(GitCommandPolicy.ValidateGlobalOptions(["-C"], false, CheckPath));
        Assert.Null(GitCommandPolicy.ValidateGlobalOptions(["-C", "/allowed", "status"], true, CheckPath));
    }

    [Fact]
    public void ToolArgumentParser_TryGetArgument()
    {
        Assert.True(ToolArgumentParser.TryGetArgument("", out var arg, out var err));
        Assert.Equal("", arg);
        Assert.Null(err);

        // The legacy {"argument": "..."} wrapper is no longer unwrapped: the payload is passed through
        // unchanged so the tool can read typed properties from it.
        Assert.True(ToolArgumentParser.TryGetArgument("{\"argument\":\"value\"}", out arg, out err));
        Assert.Equal("{\"argument\":\"value\"}", arg);

        Assert.True(ToolArgumentParser.TryGetArgument("\"string\"", out arg, out err));
        Assert.Equal("string", arg);

        Assert.False(ToolArgumentParser.TryGetArgument("{invalid", out arg, out err));
        Assert.NotNull(err);
    }

    [Fact]
    public void ToolArgumentParser_GetDisplayArgument()
    {
        Assert.Equal("{\"argument\":\"value\"}", ToolArgumentParser.GetDisplayArgument("{\"argument\":\"value\"}"));
        Assert.Equal("{invalid", ToolArgumentParser.GetDisplayArgument("{invalid"));
    }

    [Fact]
    public void ToolArgumentParser_TryGetJsonStringProperties()
    {
        Assert.True(ToolArgumentParser.TryGetJsonStringProperties("{\"path\":\"p\",\"content\":\"c\"}", out var path, out var content, "path", "content"));
        Assert.Equal("p", path);
        Assert.Equal("c", content);

        Assert.False(ToolArgumentParser.TryGetJsonStringProperties("{\"path\":\"p\"}", out path, out content, "path", "content"));
        Assert.False(ToolArgumentParser.TryGetJsonStringProperties("not-json", out path, out content, "path", "content"));
    }

    [Fact]
    public void ToolArgumentParser_TryGetJsonStringProperty()
    {
        Assert.True(ToolArgumentParser.TryGetJsonStringProperty("{\"path\":\"value\"}", out var path, "path"));
        Assert.Equal("value", path);

        Assert.False(ToolArgumentParser.TryGetJsonStringProperty("{\"path\":\"\"}", out path, "path"));
        Assert.False(ToolArgumentParser.TryGetJsonStringProperty("not-json", out path, "path"));
    }

    [Fact]
    public void ToolArgumentParser_TryGetJsonProperty()
    {
        Assert.Equal("value", ToolArgumentParser.TryGetJsonProperty("{\"path\":\"value\"}", "path"));
        Assert.Null(ToolArgumentParser.TryGetJsonProperty("not-json", "path"));
        Assert.Null(ToolArgumentParser.TryGetJsonProperty("", "path"));
        Assert.Null(ToolArgumentParser.TryGetJsonProperty("{\"other\":\"value\"}", "path"));
    }

    [Fact]
    public void WorkflowJournal_RecordAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            var journal = new WorkflowJournal(path);
            journal.Record(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, "output"));
            journal.Record(new ToolExecutionEvent("call-2", "tool", "{}", ToolExecutionStatus.Failed,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, null, "error"));
            journal.Record(new ToolExecutionEvent("call-3", "tool", "{}", ToolExecutionStatus.Cancelled,
                DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, null, null));

            Assert.Equal(3, journal.Entries.Count);
            Assert.Equal("output", journal.Entries[0].Summary);
            Assert.Equal("error", journal.Entries[1].Summary);

            var reloaded = new WorkflowJournal(path);
            Assert.Equal(3, reloaded.Entries.Count);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void WorkflowJournal_MaxEntries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            var journal = new WorkflowJournal(path);
            for (var i = 0; i < Constants.MaxWorkflowEntries + 5; i++)
                journal.Record(new ToolExecutionEvent($"call-{i}", "tool", "{}", ToolExecutionStatus.Completed,
                    DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, $"output-{i}"));

            Assert.Equal(Constants.MaxWorkflowEntries, journal.Entries.Count);
            Assert.Equal($"output-{5}", journal.Entries[0].Summary);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void WorkflowJournal_LongSummary()
    {
        var journal = new WorkflowJournal();
        var longOutput = new string('x', Constants.MaxWorkflowSummaryLength + 50);
        journal.Record(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed,
            DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, longOutput));

        Assert.EndsWith("…", journal.Entries[0].Summary);
        Assert.True(journal.Entries[0].Summary!.Length <= Constants.MaxWorkflowSummaryLength + 1);
    }

    [Fact]
    public void WorkflowJournal_EmptyOutput()
    {
        var journal = new WorkflowJournal();
        journal.Record(new ToolExecutionEvent("call-1", "tool", "{}", ToolExecutionStatus.Completed,
            DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, null, null));

        Assert.Equal("Completed", journal.Entries[0].Summary);
    }

    [Fact]
    public void WorkflowJournal_CorruptFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-workflow-{Guid.NewGuid():N}.ndjson");
        try
        {
            File.WriteAllText(path, "not-json\n{\"invalid}\n");
            var journal = new WorkflowJournal(path);
            Assert.Empty(journal.Entries);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
