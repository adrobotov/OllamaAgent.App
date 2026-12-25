using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ConversationStoreTests
{
    [Fact]
    public async Task ConversationStore_PersistsProjectIdAndReadsLegacyArray()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "conversation.json");
        try
        {
            var message = new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow);
            await ConversationStore.SaveDocumentAsync(path, new("project-1", "Test", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [message]));
            var document = await ConversationStore.LoadDocumentAsync(path);
            Assert.Equal("project-1", document!.ProjectId);
            Assert.Single(document.Messages);
            await File.WriteAllTextAsync(path, "[{\"role\":0,\"content\":\"legacy\",\"createdAt\":\"2026-01-01T00:00:00Z\"}]");
            Assert.Null((await ConversationStore.LoadDocumentAsync(path))!.ProjectId);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_SaveAndLoadRoundTripsImagesAndAttachments()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-attachments-");
        var path = Path.Combine(root.FullName, "conversation.json");
        try
        {
            var message = new ChatMessage(
                MessageRole.User, "with media", DateTimeOffset.UtcNow,
                Images: ["aGVsbG8=", "d29ybGQ="],
                Attachments: [new ChatAttachment("notes.txt", "text/plain", "attached text")]);

            await ConversationStore.SaveAsync(path, [message]);
            var restored = Assert.Single(await ConversationStore.LoadAsync(path));

            Assert.Equal(["aGVsbG8=", "d29ybGQ="], restored.Images);
            var attachment = Assert.Single(restored.Attachments!);
            Assert.Equal("notes.txt", attachment.Name);
            Assert.Equal("text/plain", attachment.MimeType);
            Assert.Equal("attached text", attachment.Content);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_SavesImagesAtTheTotalLimitAndReloadsThem()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-images-limit-");
        var path = Path.Combine(root.FullName, "conversation.json");
        try
        {
            // The largest allowed image set must still fit into MaxConversationFileBytes, otherwise the
            // conversation would be saved and then rejected on the next load.
            var image = Convert.ToBase64String(new byte[Constants.MaxImageBytes]);
            var message = new ChatMessage(MessageRole.User, "at the limit", DateTimeOffset.UtcNow, Images: [image, image]);

            await ConversationStore.SaveAsync(path, [message]);
            var restored = Assert.Single(await ConversationStore.LoadAsync(path));

            Assert.Equal(2, restored.Images!.Count);
            Assert.True(new FileInfo(path).Length < Constants.MaxConversationFileBytes);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_SaveAndLoadRoundTripsToolMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "conversation.json");
        var messages = new List<ChatMessage>
        {
            new(MessageRole.User, "list files", DateTimeOffset.UtcNow),
            new(MessageRole.Assistant, "", DateTimeOffset.UtcNow, ToolCalls: [new ChatToolCall("call-1", "list_files", "{\"path\":\".\"}")]),
            new(MessageRole.Tool, "README.md", DateTimeOffset.UtcNow, "list_files", ToolCallId: "call-1")
        };

        await ConversationStore.SaveAsync(path, messages);
        var loaded = await ConversationStore.LoadAsync(path);

        Assert.Equal(messages.Select(message => message.Role), loaded.Select(message => message.Role));
        Assert.Equal(messages.Select(message => message.Content), loaded.Select(message => message.Content));
        Assert.Equal(messages.Select(message => message.ToolName), loaded.Select(message => message.ToolName));
        Assert.Equal(messages.Select(message => message.ToolCallId), loaded.Select(message => message.ToolCallId));
        Assert.Equal(messages.Select(message => message.CreatedAt), loaded.Select(message => message.CreatedAt));
        Assert.Equal("list_files", loaded[1].ToolCalls![0].Name);
        Assert.Equal(messages[1].ToolCalls, loaded[1].ToolCalls);
        Assert.True(File.Exists(path));
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task ConversationStore_ListsOnlyConversationFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await ConversationStore.SaveAsync(Path.Combine(root, "conversation-first.json"), []);
            await ConversationStore.SaveAsync(Path.Combine(root, "conversation-second.json"), []);
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "ignore");

            var files = await ConversationStore.ListAsync(root);

            Assert.Equal(["conversation-first.json", "conversation-second.json"], files.Select(Path.GetFileName));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConversationStore_RenamesDeletesAndExportsConversation()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "conversation-old.json");
            var renamed = Path.Combine(root, "conversation-new.json");
            var export = Path.Combine(root, "export.json");
            var messages = new[] { new ChatMessage(MessageRole.User, "hello", DateTimeOffset.UtcNow) };
            await ConversationStore.SaveAsync(source, messages);

            await ConversationStore.RenameAsync(source, renamed);
            await ConversationStore.ExportAsync(renamed, export);
            var exported = await ConversationStore.LoadAsync(export);
            await ConversationStore.DeleteAsync(renamed);

            Assert.False(File.Exists(source));
            Assert.False(File.Exists(renamed));
            Assert.Equal(messages[0].Content, exported[0].Content);
            Assert.True(File.Exists(export));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ConversationStore_NewAndRenamedPathsUseFullDialogName()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ollama-agent-tests");

        var newPath = ConversationStore.NewConversationPath(directory);
        var renamedPath = ConversationStore.RenamedConversationPath(directory, "Мой рабочий диалог");

        Assert.StartsWith(Path.Combine(directory, "dialog-"), newPath, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(directory, "Мой рабочий диалог.json"), renamedPath);
    }

    [Fact]
    public async Task ConversationStore_MigratesLegacyConversationOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var legacy = Path.Combine(root, "conversation.json");
            var destination = Path.Combine(root, "dialog-20260101-010203.json");
            var messages = new[] { new ChatMessage(MessageRole.User, "legacy message", DateTimeOffset.UtcNow) };
            await ConversationStore.SaveAsync(legacy, messages);

            Assert.True(await ConversationStore.MigrateLegacyAsync(legacy, destination));
            Assert.Equal("legacy message", (await ConversationStore.LoadAsync(destination))[0].Content);
            Assert.False(await ConversationStore.MigrateLegacyAsync(legacy, destination));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConversationStore_ImportsExternalConversationWithUniqueName()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "export.json");
            var targetDirectory = Path.Combine(root, "conversations");
            await ConversationStore.SaveAsync(source, [new ChatMessage(MessageRole.User, "import me", DateTimeOffset.UtcNow)]);

            var imported = await ConversationStore.ImportAsync(source, targetDirectory);
            var loaded = await ConversationStore.LoadAsync(imported);

            Assert.StartsWith(Path.Combine(targetDirectory, "conversation-import-"), imported, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("import me", loaded[0].Content);
            Assert.Single(await ConversationStore.ListAsync(targetDirectory));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConversationStore_GetDisplayNameUsesFirstUserMessageAndFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "conversation-example.json");
            await ConversationStore.SaveAsync(path, [
                new ChatMessage(MessageRole.Assistant, "welcome", DateTimeOffset.UtcNow),
                new ChatMessage(MessageRole.User, "  Find the latest release notes\nplease", DateTimeOffset.UtcNow)
            ]);

            Assert.Equal("Find the latest release notes please", await ConversationStore.GetDisplayNameAsync(path));
            Assert.Equal("conversation-empty", await ConversationStore.GetDisplayNameAsync(Path.Combine(root, "conversation-empty.json")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConversationStore_SearchAsyncMatchesDisplayNameAndMessageContent()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await ConversationStore.SaveDocumentAsync(Path.Combine(root, "release.json"), new(null, "Release notes", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                [new ChatMessage(MessageRole.User, "Find the release", DateTimeOffset.UtcNow)]));
            await ConversationStore.SaveAsync(Path.Combine(root, "other.json"), [new ChatMessage(MessageRole.User, "Unrelated", DateTimeOffset.UtcNow)]);

            Assert.Single(await ConversationStore.SearchAsync(root, "release"));
            Assert.Single(await ConversationStore.SearchAsync(root, "find the"));
            Assert.Equal(2, (await ConversationStore.SearchAsync(root, "")).Count);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConversationStore_LoadCanBeWaitedSynchronouslyWithoutCapturingContext()
    {
        var path = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"), "conversation.json");
        try
        {
            await ConversationStore.SaveAsync(path, [new ChatMessage(MessageRole.User, "no deadlock", DateTimeOffset.UtcNow)]);
            var previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new RejectingSynchronizationContext());
#pragma warning disable xUnit1031
                var loaded = ConversationStore.LoadAsync(path).GetAwaiter().GetResult();
#pragma warning restore xUnit1031
                Assert.Equal("no deadlock", loaded[0].Content);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public async Task ConversationStore_SaveCanBeWaitedSynchronouslyWithoutCapturingContext()
    {
        var path = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"), "conversation.json");
        try
        {
            var previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new RejectingSynchronizationContext());
#pragma warning disable xUnit1031
                ConversationStore.SaveAsync(path, [new ChatMessage(MessageRole.User, "no deadlock", DateTimeOffset.UtcNow)]).GetAwaiter().GetResult();
#pragma warning restore xUnit1031
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }

            Assert.Equal("no deadlock", (await ConversationStore.LoadAsync(path))[0].Content);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public async Task ConversationStore_PreservesDocumentMetadata()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-meta-");
        var path = Path.Combine(root.FullName, "dialog.json");
        try
        {
            var created = DateTimeOffset.UtcNow.AddDays(-2);
            var updated = DateTimeOffset.UtcNow.AddHours(-1);
            var document = new ConversationDocument("project-1", "Заголовок", created, updated,
                [new ChatMessage(MessageRole.User, "hello", created)], ConversationStore.CurrentSchemaVersion);

            await ConversationStore.SaveDocumentAsync(path, document);
            var loaded = await ConversationStore.LoadDocumentAsync(path);

            Assert.NotNull(loaded);
            Assert.Equal("project-1", loaded!.ProjectId);
            Assert.Equal("Заголовок", loaded.Title);
            Assert.Equal(created, loaded.CreatedAt);
            Assert.Equal(updated, loaded.UpdatedAt);
            Assert.Equal(ConversationStore.CurrentSchemaVersion, loaded.SchemaVersion);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_PrefersDocumentTitleForDisplayName()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-title-");
        var path = Path.Combine(root.FullName, "dialog.json");
        try
        {
            var now = DateTimeOffset.UtcNow;
            await ConversationStore.SaveDocumentAsync(path, new(null, "Мой заголовок", now, now,
                [new ChatMessage(MessageRole.User, "first message", now)]));

            Assert.Equal("Мой заголовок", await ConversationStore.GetDisplayNameAsync(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ConversationStore_NewConversationPathsAreUnique()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ollama-agent-tests");

        var first = ConversationStore.NewConversationPath(directory);
        var second = ConversationStore.NewConversationPath(directory);

        Assert.NotEqual(first, second);
        Assert.StartsWith(Path.Combine(directory, "dialog-"), first, StringComparison.Ordinal);
        Assert.EndsWith(".json", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConversationStore_ExportPreservesDocumentMetadata()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-export-");
        var source = Path.Combine(root.FullName, "source.json");
        var destination = Path.Combine(root.FullName, "export.json");
        try
        {
            var created = DateTimeOffset.UtcNow.AddDays(-1);
            await ConversationStore.SaveDocumentAsync(source, new("project-1", "Экспорт", created, created,
                [new ChatMessage(MessageRole.User, "hello", created)]));

            await ConversationStore.ExportAsync(source, destination);
            var document = await ConversationStore.LoadDocumentAsync(destination);

            Assert.NotNull(document);
            Assert.Equal("project-1", document!.ProjectId);
            Assert.Equal("Экспорт", document.Title);
            Assert.Equal(created, document.CreatedAt);
            Assert.Equal(ConversationStore.CurrentSchemaVersion, document.SchemaVersion);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_ImportPreservesMetadataAndSetsProject()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-import-");
        var source = Path.Combine(root.FullName, "source.json");
        var target = Path.Combine(root.FullName, "target");
        try
        {
            var created = DateTimeOffset.UtcNow.AddDays(-3);
            await ConversationStore.SaveDocumentAsync(source, new("old-project", "Импорт", created, created,
                [new ChatMessage(MessageRole.User, "hello", created)]));

            var imported = await ConversationStore.ImportAsync(source, target, "new-project");
            var document = await ConversationStore.LoadDocumentAsync(imported);

            Assert.NotNull(document);
            Assert.Equal("new-project", document!.ProjectId);
            Assert.Equal("Импорт", document.Title);
            Assert.Equal(created, document.CreatedAt);
            Assert.Equal(ConversationStore.CurrentSchemaVersion, document.SchemaVersion);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_RejectsOversizedFile()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-large-");
        var path = Path.Combine(root.FullName, "large.json");
        try
        {
            using (var stream = File.Create(path))
                stream.SetLength(ConversationStore.MaxConversationFileBytes + 1);

            await Assert.ThrowsAsync<InvalidDataException>(() => ConversationStore.LoadDocumentAsync(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_ConcurrentSavesProduceValidDocument()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-concurrent-");
        var path = Path.Combine(root.FullName, "dialog.json");
        try
        {
            var now = DateTimeOffset.UtcNow;
            var saves = Enumerable.Range(0, 20).Select(index => ConversationStore.SaveDocumentAsync(path,
                new ConversationDocument("project", $"title-{index}", now, now,
                    [new ChatMessage(MessageRole.User, $"message-{index}", now)], ConversationStore.CurrentSchemaVersion)));

            await Task.WhenAll(saves);
            var document = await ConversationStore.LoadDocumentAsync(path);

            Assert.NotNull(document);
            Assert.Single(document!.Messages);
            Assert.StartsWith("title-", document.Title);
            Assert.Empty(Directory.GetFiles(root.FullName, "*.tmp"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_LoadsLegacyArrayWithFileTimestamps()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-legacy-");
        var path = Path.Combine(root.FullName, "legacy.json");
        try
        {
            await File.WriteAllTextAsync(path, "[{\"role\":0,\"content\":\"legacy\",\"createdAt\":\"2026-01-01T00:00:00Z\"}]");

            var document = await ConversationStore.LoadDocumentAsync(path);

            Assert.NotNull(document);
            Assert.Equal(1, document!.SchemaVersion);
            Assert.Null(document.Title);
            Assert.Equal("legacy", document.Messages[0].Content);
            Assert.True(document.CreatedAt > DateTimeOffset.MinValue);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ConversationStore_MigratesLegacyConversationToCurrentSchema()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-migrate-");
        var legacy = Path.Combine(root.FullName, "legacy.json");
        var destination = Path.Combine(root.FullName, "dialog.json");
        try
        {
            await ConversationStore.SaveAsync(legacy, [new ChatMessage(MessageRole.User, "legacy", DateTimeOffset.UtcNow)]);

            Assert.True(await ConversationStore.MigrateLegacyAsync(legacy, destination, "project-1"));
            var document = await ConversationStore.LoadDocumentAsync(destination);

            Assert.NotNull(document);
            Assert.Equal("project-1", document!.ProjectId);
            Assert.Equal(ConversationStore.CurrentSchemaVersion, document.SchemaVersion);
            Assert.False(File.Exists(legacy));
        }
        finally { root.Delete(true); }
    }
}
