using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class SessionStoreTests
{
    [Fact]
    public async Task SessionStore_RoundTripsState()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            var state = new SessionState("project-1", "chat-2.json", 128.5);

            await SessionStore.SaveAsync(path, state);
            var loaded = await SessionStore.LoadAsync(path);

            Assert.Equal("project-1", loaded.ProjectId);
            Assert.Equal("chat-2.json", loaded.ConversationFile);
            Assert.Equal(128.5, loaded.ScrollOffset);
            Assert.Equal(SessionStore.CurrentSchemaVersion, loaded.SchemaVersion);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SessionStore_MissingFileYieldsEmptySession()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            var loaded = await SessionStore.LoadAsync(path);

            Assert.Null(loaded.ProjectId);
            Assert.Null(loaded.ConversationFile);
            Assert.Equal(0, loaded.ScrollOffset);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SessionStore_CorruptFileYieldsEmptySession()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            await File.WriteAllTextAsync(path, "not-json");

            var loaded = await SessionStore.LoadAsync(path);

            Assert.Null(loaded.ProjectId);
            Assert.Null(loaded.ConversationFile);
            Assert.Equal(0, loaded.ScrollOffset);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SessionStore_NormalizesConversationFileToName()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"projectId\":\"p\",\"conversationFile\":\"/some/other/dir/chat.json\",\"scrollOffset\":10}");

            var loaded = await SessionStore.LoadAsync(path);

            Assert.Equal("chat.json", loaded.ConversationFile);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SessionStore_ClampsNegativeScrollOffset()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"projectId\":\"p\",\"scrollOffset\":-42}");

            var loaded = await SessionStore.LoadAsync(path);

            Assert.Equal(0, loaded.ScrollOffset);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SessionStore_BlankConversationFileBecomesNull()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "session.json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"projectId\":\"p\",\"conversationFile\":\"   \",\"scrollOffset\":5}");

            var loaded = await SessionStore.LoadAsync(path);

            Assert.Null(loaded.ConversationFile);
            Assert.Equal(5, loaded.ScrollOffset);
        }
        finally { directory.Delete(true); }
    }
}
