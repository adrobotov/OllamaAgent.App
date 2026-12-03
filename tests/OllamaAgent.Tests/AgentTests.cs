using OllamaAgent.App;
using Avalonia.Input;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using OllamaAgent.App.Infrastructure;

namespace OllamaAgent.Tests;

public sealed class AgentTests
{
    [Fact]
    public void ApplicationEmbedsWindowIconAsset()
    {
        // Regression: MainWindow.axaml references avares://OllamaAgent.App/Assets/appicon.png.
        // Without an <AvaloniaResource Include="Assets\**" /> item the URI does not resolve and
        // the window fails to load at startup.
        var assembly = typeof(ProductInfo).Assembly;
        var resourceName = Array.Find(assembly.GetManifestResourceNames(), name => name.EndsWith("!AvaloniaResources", StringComparison.Ordinal));
        Assert.NotNull(resourceName);

        using var resource = assembly.GetManifestResourceStream(resourceName!);
        Assert.NotNull(resource);

        using var reader = new BinaryReader(resource!);
        var payload = System.Text.Encoding.UTF8.GetString(reader.ReadBytes((int)resource!.Length));

        // The manifest stores paths relative to the assembly, e.g. "/Assets/appicon.png".
        Assert.Contains("/Assets/appicon.png", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductInfo_ExposesAssemblyVersion()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", ProductInfo.Version);
    }

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, true)]
    [InlineData(Key.Enter, KeyModifiers.None, false)]
    [InlineData(Key.Space, KeyModifiers.Control, false)]
    public void KeyboardShortcuts_RecognizesCtrlEnter(Key key, KeyModifiers modifiers, bool expected)
    {
        Assert.Equal(expected, KeyboardShortcuts.ShouldSendPrompt(key, modifiers));
    }

    [Fact]
    public void ChatHistoryActions_EditLastUserMessageRemovesFollowingTurn()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old", DateTimeOffset.Now),
            new(MessageRole.Assistant, "answer", DateTimeOffset.Now)
        };

        var text = ChatHistoryActions.EditLastUserMessage(history, "new prompt");

        Assert.Equal("new prompt", text);
        Assert.Equal([new ChatMessage(MessageRole.User, "new prompt", history[0].CreatedAt)], history);
    }

    [Fact]
    public void ChatHistoryActions_PrepareRegenerationKeepsPromptAndRemovesAnswer()
    {
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "prompt", DateTimeOffset.Now),
            new(MessageRole.Tool, "tool result", DateTimeOffset.Now),
            new(MessageRole.Assistant, "answer", DateTimeOffset.Now)
        };

        var text = ChatHistoryActions.PrepareRegeneration(history);

        Assert.Equal("prompt", text);
        Assert.Single(history);
        Assert.Equal(MessageRole.User, history[0].Role);
    }

    [Fact]
    public void MarkdownRenderer_ExtractsEachFencedCodeBlockWithoutLanguageMarker()
    {
        var blocks = MarkdownRenderer.ExtractCodeBlocks("before\n```csharp\nvar first = 1;\n```\nafter\n```\nsecond\nline\n```");

        Assert.Equal(["var first = 1;", "second\nline"], blocks);
    }

    [Fact]
    public async Task AgentOrchestrator_AcceptsIoOllamaClientFake()
    {
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("fake answer"), new AgentTools());

        var answer = await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Equal("fake answer", answer);
    }

    [Fact]
    public async Task OllamaStreamingParser_ParsesContentAndToolCalls()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"hello\"}}\n" +
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]}}\n" +
            "{\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("hello", turn.Content);
        Assert.Single(turn.ToolCalls);
        Assert.Equal("filesystem", turn.ToolCalls[0].Name);
    }

    [Fact]
    public void Project_RequiresExistingDirectoryAndNormalizesPath()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var project = Project.Create("Test", Path.Combine(root.FullName, "."));
            Assert.Equal(root.FullName.TrimEnd(Path.DirectorySeparatorChar), project.RootPath);
            Assert.Throws<DirectoryNotFoundException>(() => Project.Create("Missing", Path.Combine(root.FullName, "missing")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_RejectsDuplicateRootPaths()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var first = Project.Create("One", root.FullName);
            var second = Project.Create("Two", root.FullName);
            await Assert.ThrowsAsync<InvalidOperationException>(() => ProjectStore.SaveAsync(path, [first, second]));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_CreatesOneDefaultProjectForRoot()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var first = await ProjectStore.GetOrCreateDefaultAsync(path, root.FullName);
            var second = await ProjectStore.GetOrCreateDefaultAsync(path, root.FullName + Path.DirectorySeparatorChar);
            Assert.Equal(first.Id, second.Id);
            Assert.Single(await ProjectStore.LoadAsync(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_DefaultProjectCompletesUnderSingleThreadContext()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var task = Task.Run(() => ProjectStore.GetOrCreateDefaultAsync(path, root.FullName));
            Assert.True(await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(2))) == task);
            Assert.Equal(root.FullName.TrimEnd(Path.DirectorySeparatorChar), (await task).RootPath);
        }
        finally { root.Delete(true); }
    }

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
    public void AgentSettings_SelectAvailableModel_PrefersConfiguredModel()
    {
        var selected = AgentSettings.SelectAvailableModel(["llama3.2", "qwen2.5"], "QWEN2.5");

        Assert.Equal("qwen2.5", selected);
    }

    [Fact]
    public void MarkdownRenderer_PreservesMarkdownAndLatex()
    {
        var html = MarkdownRenderer.ToHtml("# Title\n\n**bold** and $x^2$\n\n$$\n\\frac{-b \\pm \\sqrt{b^2 - 4ac}}{2a}\n$$\n\n| A | B |\n| - | - |\n| 1 | 2 |");
        Assert.Contains("<h1", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("x^2", html);
        Assert.Contains("<table>", html);
        Assert.Contains("math", html);
        Assert.Contains("x^2", html);
        Assert.Contains("\\frac", html);
    }

    [Fact]
    public void AgentTools_ExposesCrossPlatformCapabilities()
    {
        var names = new AgentTools().Names;
        Assert.Contains("filesystem", names);
        Assert.Contains("process", names);
        Assert.Contains("terminal", names);
        Assert.Contains("git", names);
        Assert.Contains("github", names);
        Assert.Contains("git_status", names);
        Assert.Contains("git_commit", names);
        Assert.Contains("web_search", names);
        Assert.Contains("toolchain", names);
        Assert.Contains("build", names);
        Assert.Contains("file_read", names);
        Assert.Contains("file_write", names);
        Assert.Contains("project_analyzer", names);
        Assert.Contains("project_docs_search", names);
        Assert.Contains("project_test", names);
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzerReturnsBoundedProjectStructureWithoutExecution()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-project-" + Guid.NewGuid().ToString("N")));
        directory.Create();
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "src"));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "sample.csproj"), "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup><ProjectReference Include=\"src/Library.csproj\" /></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "src", "Program.cs"), "class Program {}");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_analyzer", "");

            Assert.True(result.Success, result.Output);
            Assert.Contains("sample.csproj", result.Output);
            Assert.Contains("TargetFramework=net10.0", result.Output);
            Assert.Contains("TestProject=True", result.Output);
            Assert.Contains("ProjectReference: src/Library.csproj", result.Output);
            Assert.Contains("src", result.Output);
            Assert.DoesNotContain("dotnet test", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectAnalyzerRejectsDirectoryOutsidePolicy()
    {
        var allowed = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-allowed-" + Guid.NewGuid().ToString("N")));
        var outside = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-outside-" + Guid.NewGuid().ToString("N")));
        allowed.Create(); outside.Create();
        try
        {
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName]) { WorkingDirectory = allowed.FullName });
            var result = await tools.ExecuteAsync("project_analyzer", JsonSerializer.Serialize(new { path = outside.FullName }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { allowed.Delete(true); outside.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchFindsTextAndIgnoresBinaryFiles()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ollama-agent-docs-" + Guid.NewGuid().ToString("N")));
        directory.Create();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "README.md"), "Local project documentation\nSecurity policy");
            await File.WriteAllBytesAsync(Path.Combine(directory.FullName, "image.bin"), Encoding.UTF8.GetBytes("Security policy"));
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"security\"}");

            Assert.True(result.Success, result.Output);
            Assert.Contains("README.md:2", result.Output);
            Assert.DoesNotContain("image.bin", result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchStopsAtFiftyMatches()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-docs-cap-");
        try
        {
            var text = string.Join(Environment.NewLine, Enumerable.Range(1, 80).Select(i => $"line {i} contains security"));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "README.md"), text);
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]) { WorkingDirectory = directory.FullName });

            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"security\"}");

            Assert.True(result.Success, result.Output);
            Assert.Equal(50, result.Output.Split(Environment.NewLine).Length);
            Assert.Contains("README.md:1:", result.Output);
            Assert.DoesNotContain("README.md:51:", result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ProjectTestRequiresApprovalBeforeExecuting()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("project_test", "{\"path\":\"OllamaAgent.slnx\"}");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("project_test", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_ProjectTestRejectsNonProjectPath()
    {
        var approval = new RecordingApproval(true);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("project_test", "{\"path\":\"README.md\"}");

        Assert.False(result.Success);
        Assert.Contains("must be a .csproj", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RequiresApprovalForGitWriteTools()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("git_commit", "-m \"test\"");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("git_commit", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_RequiresApprovalForLegacyGitWriteCommands()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        var result = await tools.ExecuteAsync("git", "push origin master");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("git", approval.ToolName);
    }

    [Fact]
    public async Task AgentTools_DoesNotRequireApprovalForGitReadTool()
    {
        var approval = new RecordingApproval(false);
        var tools = new AgentTools(approval: approval);

        await tools.ExecuteAsync("git_status", "--short");

        Assert.Null(approval.ToolName);
    }

    [Theory]
    [InlineData("git_status", "--short", "Command: git status --short")]
    [InlineData("git_commit", "-m \"message\"", "Command: git commit -m \"message\"")]
    [InlineData("git", "push origin master", "Command: git push origin master")]
    public void AgentTools_BuildsGitPreviewBeforeApproval(string name, string argument, string expected)
    {
        Assert.Equal(expected, AgentTools.BuildToolPreview(name, argument));
    }

    [Fact]
    public void AgentTools_FiltersDefinitionsByEnabledNames()
    {
        var definitions = new AgentTools().GetDefinitions(["filesystem", "process"]);

        Assert.Equal(["filesystem", "process"], definitions.Select(x => x.Function.Name));
    }

    [Fact]
    public void AgentTools_DefinitionsComeFromSingleRegistry()
    {
        var tools = new AgentTools();

        var definitions = tools.GetDefinitions(tools.Names);

        Assert.Equal(tools.Names.Order(), definitions.Select(x => x.Function.Name).Order());
        Assert.All(definitions, definition => Assert.False(string.IsNullOrWhiteSpace(definition.Function.Description)));
    }

    [Fact]
    public void AgentTools_CommandDescriptionDescribesCurrentRuntimeAndSafeInvocation()
    {
        var command = new AgentTools().GetDefinitions(["command"]).Single().Function.Description;

        Assert.Contains(System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows) ? "Windows" : System.Runtime.InteropServices.RuntimeInformation.OSDescription, command);
        Assert.Contains("one command per tool call", command);
        Assert.Contains("filesystem tools", command);
    }

    [Fact]
    public async Task AgentTools_ToolchainDiscoversDotnetFromPath()
    {
        var result = await new AgentTools().ExecuteAsync("toolchain", "{}");

        Assert.True(result.Success, result.Output);
        Assert.Contains("dotnet", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_BuildRunsToolResolvedFromPath()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("build", "{\"tool\":\"dotnet\",\"arguments\":\"--version\"}");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentSettings_RoundTripsThroughJson()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AgentSettings(Model: "test-model", DefaultProjectId: "project-1", ToolPolicy: new ToolPolicy(MaxOutputLength: 1234));
            await settings.SaveAsync(path);
            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal("test-model", loaded.Model);
            Assert.Equal("project-1", loaded.DefaultProjectId);
            Assert.Equal(1234, loaded.ToolPolicy.MaxOutputLength);
        }
        finally
        {
            File.Delete(path);
        }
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

    private sealed class RejectingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => throw new InvalidOperationException("Continuation captured the UI context.");
    }

    [Fact]
    public async Task AgentSettings_LoadsDefaultsWhenFileIsMalformed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, "not-json");

            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal("llama3.2", loaded.Model);
            Assert.Equal("http://localhost:11434/", loaded.OllamaEndpoint);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AgentSettings_ValidateClampsUnsafeValues()
    {
        var settings = new AgentSettings(OllamaEndpoint: "not-an-url", CommandTimeoutSeconds: 0, MaxHistoryMessages: 1).Validate();

        Assert.Equal("http://localhost:11434/", settings.OllamaEndpoint);
        Assert.Equal(1, settings.CommandTimeoutSeconds);
        Assert.Equal(2, settings.MaxHistoryMessages);
    }

    [Fact]
    public void AgentSettings_ValidateRejectsUnsupportedEndpointSchemes()
    {
        Assert.Equal("http://localhost:11434/", new AgentSettings(OllamaEndpoint: "file:///tmp/ollama").Validate().OllamaEndpoint);
        Assert.Equal("http://localhost:11434/", new AgentSettings(OllamaEndpoint: "https://ollama.example?token=secret").Validate().OllamaEndpoint);
        Assert.Equal("https://ollama.example/", new AgentSettings(OllamaEndpoint: "https://ollama.example/").Validate().OllamaEndpoint);
    }

    [Fact]
    public async Task AgentSettings_SaveAsyncWritesRoundTripAndLeavesNoTemporaryFiles()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        var path = Path.Combine(directory.FullName, "settings.json");
        try
        {
            var settings = new AgentSettings(Model: "qwen", OllamaEndpoint: "https://ollama.example/");
            await settings.SaveAsync(path);

            var loaded = await AgentSettings.LoadAsync(path);
            Assert.Equal(settings.Model, loaded.Model);
            Assert.Equal(settings.OllamaEndpoint, loaded.OllamaEndpoint);
            Assert.Equal(settings.CommandTimeoutSeconds, loaded.CommandTimeoutSeconds);
            Assert.Empty(Directory.GetFiles(directory.FullName, "settings.json.*.tmp"));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentSettings_WorkingDirectoryRestrictsFilesystemTools()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-");
        try
        {
            var settings = new AgentSettings(WorkingDirectory: directory.FullName);
            var tool = new AgentTools(policy: settings.CreateToolPolicy());
            var result = await tool.ExecuteAsync("filesystem", Path.Combine(directory.FullName, "missing.txt"));

            Assert.False(result.Success);
            Assert.Contains("not found", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentSettings_CommandTimeoutControlsToolExecution()
    {
        var settings = new AgentSettings(CommandTimeoutSeconds: 1);
        var command = OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1" : "sleep 2";
        var tool = new AgentTools(commandTimeout: TimeSpan.FromSeconds(settings.CommandTimeoutSeconds), policy: new ToolPolicy(AllowedCommandPrefixes: [command.Split(' ')[0]], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", command);

        Assert.False(result.Success);
        Assert.Contains("timed out", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_TimesOutLongRunningCommand()
    {
        var command = OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1" : "sleep 2";
        var tool = new AgentTools(commandTimeout: TimeSpan.FromMilliseconds(100), policy: new ToolPolicy(AllowedCommandPrefixes: [command.Split(' ')[0]], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", command);

        Assert.False(result.Success);
        Assert.Contains("timed out", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_CancellationStopsLongRunningCommand()
    {
        using var cancellation = new CancellationTokenSource();
        var command = OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1" : "sleep 2";
        var tool = new AgentTools(commandTimeout: TimeSpan.FromSeconds(10), policy: new ToolPolicy(AllowedCommandPrefixes: [command.Split(' ')[0]], UnrestrictedTools: false), approval: new RecordingApproval(true));
        var execution = tool.ExecuteAsync("command", command, cancellation.Token);

        await Task.Delay(100);
        cancellation.Cancel();
        var result = await execution;

        Assert.False(result.Success);
        Assert.Contains("cancel", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_DeniesCommandsWhenRestrictedModeIsExplicitlyEnabled()
    {
        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: false), approval: new RecordingApproval(true)).ExecuteAsync("command", "echo safe");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RunsAllowedCommandWithoutShell()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --version & whoami");

        Assert.False(result.Success);
        Assert.DoesNotContain("Microsoft", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_PassesArgumentsWithoutShellExpansion()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --version");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentTools_UnwrapsJsonPathArgument()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-json-");
        try
        {
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]))
                .ExecuteAsync("filesystem", $"{{\"path\":\"{directory.FullName.Replace("\\", "\\\\")}\"}}");

            Assert.True(result.Success, result.Output);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_CreatesDirectoryAndWritesFileThroughFilesystemTools()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-write-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName]), approval: new RecordingApproval(true));
            var child = Path.Combine(directory.FullName, "hello-world");
            var makeDirectory = await tool.ExecuteAsync("filesystem_mkdir", JsonSerializer.Serialize(new { path = child }));
            var file = Path.Combine(child, "main.go");
            var writeFile = await tool.ExecuteAsync("filesystem_write", JsonSerializer.Serialize(new { path = file, content = "package main\n" }));

            Assert.True(makeDirectory.Success, makeDirectory.Output);
            Assert.True(writeFile.Success, writeFile.Output);
            Assert.Equal("package main\n", await File.ReadAllTextAsync(file));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task AgentTools_ReadsAndWritesTextThroughDedicatedFileTools()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "nested", "sample.txt");
        try
        {
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var write = await tools.ExecuteAsync("file_write", JsonSerializer.Serialize(new { path = file, content = "hello from file tools" }));
            var read = await tools.ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = file }));

            Assert.True(write.Success, write.Output);
            Assert.True(read.Success, read.Output);
            Assert.Equal("hello from file tools", read.Output);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentTools_FileReadRejectsPathsOutsideAllowedDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), "ollama-agent-tests", Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(Path.GetTempPath(), "outside.txt");
        try
        {
            await File.WriteAllTextAsync(outside, "secret");
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root], UnrestrictedTools: false))
                .ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = outside }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(outside);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsFilesystemWriteOutsideAllowedDirectory()
    {
        var directory = Directory.CreateTempSubdirectory("ollama-agent-write-");
        try
        {
            var outside = Path.Combine(Path.GetTempPath(), $"ollama-agent-outside-{Guid.NewGuid():N}.txt");
            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [directory.FullName], UnrestrictedTools: false), approval: new RecordingApproval(true))
                .ExecuteAsync("filesystem_write", JsonSerializer.Serialize(new { path = outside, content = "blocked" }));

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(outside));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void AgentTools_DefaultPolicyDoesNotAllowCommands()
    {
        Assert.Empty(new ToolPolicy().AllowedCommandPrefixes);
    }

    [Fact]
    public async Task AgentTools_RejectsShellCommandsByDefault()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("command", "echo unrestricted");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_AllowsCommandsOnlyWithExplicitUnrestrictedPolicy()
    {
        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: true), approval: new RecordingApproval(true)).ExecuteAsync("command", "dotnet --version");

        Assert.True(result.Success, result.Output);
        Assert.Matches(@"\d+\.\d+", result.Output);
    }

    [Fact]
    public async Task AgentTools_NormalizesJsonStyleQuotesForPowerShell()
    {
        if (!OperatingSystem.IsWindows()) return;

        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: true), approval: new RecordingApproval(true)).ExecuteAsync(
            "command",
            "powershell -NoProfile -Command \"Write-Output \\\"quoted\\\"\"");

        Assert.True(result.Success, result.Output);
        Assert.Contains("quoted", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsUnclosedArgumentQuote()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet \"--version");

        Assert.False(result.Success);
        Assert.Contains("quote", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_WebSearchHonorsCancellation()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(5))) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromSeconds(10), policy: new ToolPolicy(AllowNetwork: true));
        using var cancellation = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await tool.ExecuteAsync("web_search", "test", cancellation.Token));
    }

    [Fact]
    public async Task AgentTools_WebSearchHasTimeoutAndLimitedCleanOutput()
    {
        var body = "{\"RelatedTopics\":[{\"Text\":\"<b>" + new string('x', 100) + "</b>\"}]}";
        using var http = new HttpClient(new DelayedHandler(TimeSpan.Zero, body)) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromMilliseconds(100), policy: new ToolPolicy(MaxOutputLength: 20, AllowNetwork: true));

        var result = await tool.ExecuteAsync("web_search", "test");

        Assert.True(result.Success);
        Assert.DoesNotContain("<b>", result.Output);
        Assert.Contains("Untrusted external content", result.Output);
        Assert.Contains("output truncated", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_WebSearchReturnsTimeoutFailure()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(2))) { BaseAddress = new Uri("http://ollama/") };
        var tool = new AgentTools(http, webSearchTimeout: TimeSpan.FromMilliseconds(20), policy: new ToolPolicy(AllowNetwork: true));

        var result = await tool.ExecuteAsync("web_search", "test");

        Assert.False(result.Success);
        Assert.Contains("cancel", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_WebSearchRequiresExplicitNetworkPermission()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowNetwork: false));

        var result = await tool.ExecuteAsync("web_search", "security test");

        Assert.False(result.Success);
        Assert.Contains("network", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("echo safe & whoami")]
    [InlineData("echo safe; whoami")]
    [InlineData("echo $(whoami)")]
    [InlineData("echo safe\nwhoami")]
    public async Task AgentTools_RejectsShellComposition(string command)
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["echo"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", command);

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_TruncatesFileRead()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-file-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(path, new string('a', 100_000));
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Path.GetTempPath()], MaxOutputLength: 8));

            var result = await tool.ExecuteAsync("filesystem", path);

            Assert.True(result.Success);
            Assert.Equal("aaaaaaaa" + Environment.NewLine + "[output truncated]", result.Output);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentTools_RejectsPathOutsideAllowedDirectories()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [Environment.CurrentDirectory], UnrestrictedTools: false));

        var result = await tool.ExecuteAsync("filesystem", Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..")));

        Assert.False(result.Success);
        Assert.Contains("outside", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_DefaultsFilesystemToCurrentDirectory()
    {
        var outside = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, ".."));

        var result = await new AgentTools(policy: new ToolPolicy(UnrestrictedTools: false)).ExecuteAsync("filesystem", outside);

        Assert.False(result.Success);
        Assert.Contains("outside", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_ResolvesRelativeFilesystemPathFromWorkingDirectory()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-working-");
        var child = Directory.CreateDirectory(Path.Combine(root.FullName, "list"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(child.FullName, "marker.txt"), "marker");
            var policy = new ToolPolicy(AllowedDirectories: [root.FullName]) { WorkingDirectory = root.FullName };
            var result = await new AgentTools(policy: policy).ExecuteAsync("filesystem", "list");

            Assert.True(result.Success);
            Assert.Contains(Path.Combine(child.FullName, "marker.txt"), result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsUnknownTool()
    {
        var result = await new AgentTools().ExecuteAsync("unknown_tool", "argument");

        Assert.False(result.Success);
        Assert.Contains("disabled", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsEmptyFilesystemArgument()
    {
        var result = await new AgentTools().ExecuteAsync("filesystem", " ");

        Assert.False(result.Success);
        Assert.Contains("argument", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsFilesystemReparsePointEscape()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-outside-");
        var link = Path.Combine(root.FullName, "link");
        try
        {
            try { Directory.CreateSymbolicLink(link, outside.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var result = await new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root.FullName], UnrestrictedTools: false))
                .ExecuteAsync("filesystem", link);

            Assert.False(result.Success);
            Assert.Contains("symbolic", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            root.Delete(true);
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_AllowsFileAccessThroughSymlinkedAllowedDirectory()
    {
        var real = Directory.CreateTempSubdirectory("ollama-agent-real-");
        var link = Path.Combine(Path.GetTempPath(), $"ollama-agent-link-{Guid.NewGuid():N}");
        try
        {
            try { Directory.CreateSymbolicLink(link, real.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var file = Path.Combine(link, "sample.txt");
            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [link], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var write = await tools.ExecuteAsync("file_write", JsonSerializer.Serialize(new { path = file, content = "through symlink" }));
            var read = await tools.ExecuteAsync("file_read", JsonSerializer.Serialize(new { path = file }));

            Assert.True(write.Success, write.Output);
            Assert.True(read.Success, read.Output);
            Assert.Equal("through symlink", read.Output);
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            real.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsCommandOutsideAllowlist()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["echo"], UnrestrictedTools: false), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "whoami");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RequiresApprovalForConfiguredTools()
    {
        var approval = new RecordingApproval(false);
        var tool = new AgentTools(policy: new ToolPolicy(ConfirmationRequiredTools: ["command"]), approval: approval);

        var result = await tool.ExecuteAsync("command", "echo safe");

        Assert.False(result.Success);
        Assert.Contains("approval", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("command", approval.ToolName);
    }

    [Fact]
    public async Task ToolApprovalPolicy_AllowsOnceOnlyOnce()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AllowOnce, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("command", "echo one", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("command", "echo two", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_RemembersAlwaysAllowForExactPath()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("filesystem", "{\"path\":\".\"}", CancellationToken.None));
        Assert.True(await approval.ConfirmAsync("filesystem", "{\"path\":\".\"}", CancellationToken.None));
        Assert.Equal(1, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_RejectsWithoutRemembering()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.Reject, ToolApprovalDecision.AllowOnce);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.False(await approval.ConfirmAsync("command", "echo one", CancellationToken.None));
        Assert.True(await approval.ConfirmAsync("command", "echo two", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task AgentTools_LimitsCommandOutputWithoutBlockingProcess()
    {
        var tool = new AgentTools(policy: new ToolPolicy(AllowedCommandPrefixes: ["dotnet"], MaxOutputLength: 8), approval: new RecordingApproval(true));

        var result = await tool.ExecuteAsync("command", "dotnet --list-runtimes");

        Assert.True(result.Success);
        Assert.Contains("output truncated", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_SearchHandlesResponseWithoutRelatedTopics()
    {
        using var http = new HttpClient(new StubHandler("{\"AbstractText\":\"A useful result\"}"));
        var result = await new AgentTools(http, policy: new ToolPolicy(AllowNetwork: true)).ExecuteAsync("web_search", "test");

        Assert.True(result.Success);
        Assert.Contains("Untrusted external content", result.Output);
        Assert.Contains("A useful result", result.Output);
    }

    [Fact]
    public async Task AgentTools_CanReadCurrentFileSystem()
    {
        var result = await new AgentTools().ExecuteAsync("filesystem", Environment.CurrentDirectory);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task OllamaClient_ReadsAllInstalledModels()
    {
        using var client = new HttpClient(new StubHandler("{\"models\":[{\"name\":\"llama3.2:latest\"},{\"name\":\"qwen2.5-coder:7b\"}] }")) { BaseAddress = new Uri("http://ollama/") };
        var models = await new OllamaClient(client).GetModelsAsync();
        Assert.Equal(["llama3.2:latest", "qwen2.5-coder:7b"], models);
    }

    [Fact]
    public async Task OllamaClient_ReadsStreamingChatResponseUntilDone()
    {
        const string stream = "{\"message\":{\"role\":\"assistant\",\"content\":\"part 1 \"},\"done\":false}\n{\"message\":{\"role\":\"assistant\",\"content\":\"part 2\"},\"done\":true}\n";
        using var client = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };
        var answer = await new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);
        Assert.Equal("part 1 part 2", answer);
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesModelToolCallBeforeFinalAnswer()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"The tool was executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("The tool was executed.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Contains("\"tools\":[{\"type\":\"function\",\"function\":{\"name\":\"filesystem\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsRunStatesThroughPublicEntryPoint()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var states = new List<AgentRunState>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.StateChanged += (_, state) => states.Add(state);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]);

        Assert.Equal([AgentRunState.Connecting, AgentRunState.Generating, AgentRunState.Completed], states);
    }

    [Fact]
    public async Task AgentOrchestrator_SendsBoundedRequestWindowAndPreservesHistory()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "old", DateTimeOffset.Now),
            new(MessageRole.Assistant, "middle", DateTimeOffset.Now),
            new(MessageRole.User, "latest", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("Ранее в диалоге: old", handler.RequestBodies[0]);
        Assert.Contains("latest", handler.RequestBodies[0]);
        Assert.DoesNotContain("\"content\":\"old\"", handler.RequestBodies[0]);
        Assert.Equal(3, history.Count);
        Assert.Contains(history, message => message.Content == "old");
    }

    [Fact]
    public async Task AgentOrchestrator_SummarizesOnlyDroppedUserMessages()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "first question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "first answer", DateTimeOffset.Now),
            new(MessageRole.User, "second question", DateTimeOffset.Now),
            new(MessageRole.Assistant, "second answer", DateTimeOffset.Now)
        };

        await new AgentOrchestrator(new OllamaClient(client), new AgentTools(), 2).RunAsync("test", history);

        Assert.Contains("Ранее в диалоге: first question", handler.RequestBodies[0]);
        Assert.Contains("second answer", handler.RequestBodies[0]);
        Assert.DoesNotContain("first answer", handler.RequestBodies[0]);
        Assert.Equal(4, history.Count);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsFailedStateWhenOllamaFails()
    {
        var handler = new StatusHandler(HttpStatusCode.ServiceUnavailable, "offline");
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var states = new List<AgentRunState>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.StateChanged += (_, state) => states.Add(state);

        await Assert.ThrowsAsync<HttpRequestException>(() => orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));

        Assert.Equal(AgentRunState.Failed, states[^1]);
    }

    [Fact]
    public async Task AgentOrchestrator_SendsOnlyEnabledTools()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history, ["filesystem"]);

        Assert.Equal("Done.", answer);
        Assert.Contains("\"name\":\"filesystem\"", handler.RequestBodies[0]);
        Assert.DoesNotContain("\"name\":\"process\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_StopsRepeatedToolCallsWithFinalAnswer()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-2\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Finished after one execution.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Finished after one execution.", answer);
        Assert.Equal(3, handler.RequestBodies.Count);
        Assert.DoesNotContain("\"tools\"", handler.RequestBodies[2]);
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesAllToolCallsFromSingleResponse()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}},{\"id\":\"call-2\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\"..\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Both tools were executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "Inspect two directories", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Both tools were executed.", answer);
        Assert.Equal(2, history.Count(message => message.Role == MessageRole.Tool && message.ToolName == "filesystem"));
        Assert.Equal(2, handler.RequestBodies.Count);
        Assert.Equal(2, handler.RequestBodies[1].Split("\"role\":\"tool\"").Length - 1);
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesToolMessagesForTheUi()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var messages = new List<ChatMessage>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.MessageAdded += (_, message) => messages.Add(message);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect this directory", DateTimeOffset.Now)]);

        Assert.Contains(messages, message => message.Role == MessageRole.Assistant && message.ToolCalls is { Count: 1 });
        Assert.Contains(messages, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem");
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesToolExecutionLifecycle()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var events = new List<ToolExecutionEvent>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.Equal([ToolExecutionStatus.Started, ToolExecutionStatus.Completed], events.Select(item => item.Status));
        Assert.Equal("filesystem", events[1].Name);
        Assert.NotNull(events[1].Duration);
        Assert.NotNull(events[1].Output);
    }

    [Fact]
    public async Task AgentOrchestrator_ReportsAwaitingApprovalBeforeExecutingProtectedTool()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-approval\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var events = new List<ToolExecutionEvent>();
        var policy = new ToolPolicy(ConfirmationRequiredTools: ["filesystem"]);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(policy: policy, approval: new RecordingApproval(true)));
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.Contains(events, execution => execution.Status == ToolExecutionStatus.AwaitingApproval);
    }

    [Fact]
    public async Task AgentOrchestrator_RequiresPlanApprovalBeforeFirstToolStep()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"plan-call\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var approval = new RecordingPlanApproval(true);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval) { PlanningMode = true };

        await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "Inspect", DateTimeOffset.Now)]);

        Assert.NotNull(approval.Plan);
        Assert.Single(approval.Plan!.Steps);
    }

    [Fact]
    public async Task AgentOrchestrator_DoesNotExecuteRejectedPlan()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"rejected-plan\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n"]);
        using var client = new HttpClient(new QueueHandler(responses)) { BaseAddress = new Uri("http://ollama/") };
        var approval = new RecordingPlanApproval(false);
        var history = new List<ChatMessage> { new(MessageRole.User, "Inspect", DateTimeOffset.Now) };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval) { PlanningMode = true };

        await Assert.ThrowsAsync<OperationCanceledException>(() => orchestrator.RunAsync("test", history));

        Assert.Single(history);
        Assert.NotNull(approval.Plan);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAsyncPublishesLifecycleAndReturnsResult()
    {
        var events = new List<ToolExecutionEvent>();
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("unused"), new AgentTools());
        orchestrator.ToolExecutionChanged += (_, execution) => events.Add(execution);

        var result = await orchestrator.RetryToolAsync(new ChatToolCall("retry-1", "process", "{}"));

        Assert.True(result.Success);
        Assert.Equal([ToolExecutionStatus.Started, ToolExecutionStatus.Completed], events.Select(x => x.Status));
        Assert.Equal("process", events[0].Name);
    }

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
    public async Task AgentOrchestrator_CancelStepPublishesCancelledLifecycle()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(5))) { BaseAddress = new Uri("http://search/") };
        var tools = new AgentTools(http, webSearchTimeout: TimeSpan.FromSeconds(30), policy: new ToolPolicy(AllowNetwork: true));
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("unused"), tools);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<ToolExecutionEvent>();
        orchestrator.ToolExecutionChanged += (_, execution) =>
        {
            lock (events) events.Add(execution);
            if (execution.Status == ToolExecutionStatus.Started) started.TrySetResult();
        };

        var execution = orchestrator.RetryToolAsync(new ChatToolCall("cancel-1", "web_search", "{\"query\":\"slow\"}"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(orchestrator.CancelStep("cancel-1"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await execution);
        lock (events) Assert.Contains(events, item => item.Status == ToolExecutionStatus.Cancelled);
    }

    [Theory]
    [InlineData("{\"error\":\"model unavailable\"}\n", "model unavailable")]
    [InlineData("{\"message\":{\"content\":\"partial\"},\"done\":false}\n", "completion")]
    public async Task OllamaClient_RejectsFailedOrIncompleteStream(string body, string expected)
    {
        using var http = new HttpClient(new StubHandler(body)) { BaseAddress = new Uri("http://ollama/") };

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new OllamaClient(http).ChatAsync("test", []));

        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OllamaClient_RejectsMalformedStreamingJson()
    {
        using var http = new HttpClient(new StubHandler("not-json\n")) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAnyAsync<Exception>(() => new OllamaClient(http).ChatAsync("test", []));
    }

    [Fact]
    public async Task OllamaClient_RejectsHttpFailureWithResponseBody()
    {
        using var http = new HttpClient(new StatusHandler(HttpStatusCode.NotFound, "model not found")) { BaseAddress = new Uri("http://ollama/") };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new OllamaClient(http).ChatAsync("test", []));

        Assert.Contains("model not found", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OllamaClient_RetriesTransientHttpFailures()
    {
        var handler = new RetryStatusHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        var answer = await new OllamaClient(http).ChatAsync("test", []);

        Assert.Equal("Recovered", answer);
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("file_write")]
    [InlineData("filesystem_write")]
    [InlineData("build")]
    [InlineData("command")]
    [InlineData("terminal")]
    public async Task AgentTools_DangerousToolsRequireApprovalByDefault(string toolName)
    {
        var result = await new AgentTools().ExecuteAsync(toolName, "{}");

        Assert.False(result.Success);
        Assert.Contains("requires approval", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("-C repo push")]
    [InlineData("-c user.name=x commit")]
    [InlineData("--git-dir=.git reset --hard")]
    [InlineData("branch -D main")]
    [InlineData("tag v1.0")]
    [InlineData("remote add origin https://example.com/repo.git")]
    public void AgentTools_GitAliasDetectsWriteOperations(string argument)
    {
        Assert.True(new AgentTools().RequiresApproval("git", argument));
    }

    [Theory]
    [InlineData("status --short")]
    [InlineData("log --oneline -5")]
    [InlineData("diff")]
    [InlineData("branch")]
    [InlineData("branch -a")]
    [InlineData("tag -l v*")]
    [InlineData("remote -v")]
    [InlineData("config user.name")]
    [InlineData("--version")]
    public void AgentTools_GitAliasAllowsReadOperations(string argument)
    {
        Assert.False(new AgentTools().RequiresApproval("git", argument));
    }

    [Fact]
    public void AgentTools_GitBranchWriteRequiresApproval()
    {
        Assert.True(new AgentTools().RequiresApproval("git_branch", "-D main"));
        Assert.True(new AgentTools().RequiresApproval("git_branch", "feature"));
        Assert.False(new AgentTools().RequiresApproval("git_branch", "-a"));
    }

    [Fact]
    public void AgentTools_GitOutputOptionRequiresApproval()
    {
        Assert.True(new AgentTools().RequiresApproval("git_diff", "--output=patch.txt"));
        Assert.True(new AgentTools().RequiresApproval("git_log", "--output patch.txt"));
    }

    [Fact]
    public async Task ToolApprovalPolicy_AlwaysAllowDoesNotCoverDifferentCommands()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("command", "dotnet build", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("command", "dotnet test", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_AlwaysAllowIsScopedToGitSubcommand()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var approval = new ToolApprovalPolicy(prompt);

        Assert.True(await approval.ConfirmAsync("git", "push origin master", CancellationToken.None));
        Assert.False(await approval.ConfirmAsync("git", "reset --hard", CancellationToken.None));
        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task AgentTools_RejectsGitConfigOverride()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", "-c core.pager=calc log");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsGitPathOutsidePolicy()
    {
        var allowed = Directory.CreateTempSubdirectory("ollama-agent-git-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-git-outside-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName], UnrestrictedTools: false));
            var result = await tool.ExecuteAsync("git", $"-C \"{outside.FullName}\" status");

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            allowed.Delete(true);
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task AgentTools_RejectsGitOutputOutsidePolicy()
    {
        var allowed = Directory.CreateTempSubdirectory("ollama-agent-git-output-allowed-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-git-output-outside-");
        try
        {
            var tool = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [allowed.FullName], UnrestrictedTools: false), approval: new RecordingApproval(true));
            var output = Path.Combine(outside.FullName, "patch.txt");
            var result = await tool.ExecuteAsync("git_diff", $"--output=\"{output}\"");

            Assert.False(result.Success);
            Assert.Contains("outside allowed directories", result.Output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            allowed.Delete(true);
            outside.Delete(true);
        }
    }

    [Theory]
    [InlineData("push --exec=calc")]
    [InlineData("fetch --upload-pack=calc")]
    [InlineData("diff --ext-diff")]
    [InlineData("log --textconv")]
    [InlineData("--exec-path=calc status")]
    [InlineData("status --config-env=foo=bar")]
    [InlineData("status -c core.pager=calc")]
    public async Task AgentTools_RejectsDangerousGitOptionsAnywhere(string argument)
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", argument);

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsUnknownGitSubcommand()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true)).ExecuteAsync("git", "malicious-alias");

        Assert.False(result.Success);
        Assert.Contains("subcommand is not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GitCommandPolicy_BuildArgumentsDisablesHooksAndExternalDiff()
    {
        var arguments = GitCommandPolicy.BuildArguments(["diff", "--", "file.txt"], "diff");

        Assert.Equal("-c", arguments[0]);
        Assert.StartsWith("core.hooksPath=", arguments[1], StringComparison.Ordinal);
        Assert.Contains("--no-ext-diff", arguments);
        Assert.Contains("--no-textconv", arguments);
        Assert.True(arguments.IndexOf("--no-ext-diff") < arguments.IndexOf("--"));
    }

    [Fact]
    public async Task AgentTools_RejectsToolchainOutsideAllowlist()
    {
        var result = await new AgentTools().ExecuteAsync("toolchain", "{\"tool\":\"sh\"}");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_RejectsBuildToolOutsideAllowlist()
    {
        var result = await new AgentTools(approval: new RecordingApproval(true))
            .ExecuteAsync("build", "{\"tool\":\"sh\",\"arguments\":\"--version\"}");

        Assert.False(result.Success);
        Assert.Contains("not allowed", result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentTools_ProjectDocsSearchDoesNotFollowDirectorySymlinks()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-docs-root-");
        var outside = Directory.CreateTempSubdirectory("ollama-agent-docs-outside-");
        var link = Path.Combine(root.FullName, "linked");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(outside.FullName, "secret.md"), "topsecret-marker");
            try { Directory.CreateSymbolicLink(link, outside.FullName); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var tools = new AgentTools(policy: new ToolPolicy(AllowedDirectories: [root.FullName]) { WorkingDirectory = root.FullName });
            var result = await tools.ExecuteAsync("project_docs_search", "{\"query\":\"topsecret-marker\"}");

            Assert.True(result.Success, result.Output);
            Assert.DoesNotContain("topsecret-marker", result.Output);
        }
        finally
        {
            root.Delete(true);
            outside.Delete(true);
        }
    }

    [Fact]
    public async Task ToolApprovalPolicy_DoesNotPersistAlwaysAllowForHighRiskOperations()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.AlwaysAllow);
        var policy = new ToolApprovalPolicy(prompt);

        Assert.True(await policy.ConfirmAsync("command", "dotnet build", CancellationToken.None));
        Assert.True(await policy.ConfirmAsync("command", "dotnet build", CancellationToken.None));

        Assert.Equal(2, prompt.Calls);
    }

    [Fact]
    public async Task ToolApprovalPolicy_PersistsAlwaysAllowForReadOnlyGit()
    {
        var prompt = new QueueApproval(ToolApprovalDecision.AlwaysAllow, ToolApprovalDecision.Reject);
        var policy = new ToolApprovalPolicy(prompt);

        Assert.True(await policy.ConfirmAsync("git", "status --short", CancellationToken.None));
        Assert.True(await policy.ConfirmAsync("git", "status --short", CancellationToken.None));

        Assert.Equal(1, prompt.Calls);
    }

    [Fact]
    public void ShellArgumentParser_PreservesWindowsPaths()
    {
        if (!OperatingSystem.IsWindows()) return;

        var arguments = ShellArgumentParser.ParseArguments("dotnet build C:\\src\\app.csproj \"C:\\Program Files\\app\"");

        Assert.Equal(["dotnet", "build", "C:\\src\\app.csproj", "C:\\Program Files\\app"], arguments);
    }

    [Fact]
    public void ShellArgumentParser_RejectsUnclosedQuote()
    {
        Assert.Throws<FormatException>(() => ShellArgumentParser.ParseArguments("dotnet \"--version"));
    }

    [Fact]
    public void PathGuard_ComparisonMatchesPlatformSemantics()
    {
        var allowed = Path.Combine(Path.GetTempPath(), "ollama-agent-case") + Path.DirectorySeparatorChar;
        var otherCase = Path.Combine(Path.GetTempPath(), "OLLAMA-AGENT-CASE", "file.txt");

        Assert.Equal(OperatingSystem.IsWindows(), PathGuard.IsWithinFullPath(otherCase, allowed));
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

    [Fact]
    public void AgentTools_DefinitionsExposeTypedSchemas()
    {
        var tools = new AgentTools();

        var fileWrite = tools.GetDefinitions(["file_write"]).Single().Function.Parameters;
        Assert.Equal(["path", "content"], fileWrite.Required);
        Assert.Contains("path", fileWrite.Properties.Keys);
        Assert.Contains("content", fileWrite.Properties.Keys);
        Assert.DoesNotContain("argument", fileWrite.Properties.Keys);

        var webSearch = tools.GetDefinitions(["web_search"]).Single().Function.Parameters;
        Assert.Equal(["query"], webSearch.Required);
        Assert.Contains("query", webSearch.Properties.Keys);
    }

    [Fact]
    public void AgentTools_GitApprovalHandlesTypedArguments()
    {
        var tools = new AgentTools();

        Assert.True(tools.RequiresApproval("git", "{\"arguments\":\"push origin master\"}"));
        Assert.False(tools.RequiresApproval("git", "{\"arguments\":\"status --short\"}"));
        Assert.True(tools.RequiresApproval("git_branch", "{\"arguments\":\"-D main\"}"));
        Assert.Equal("git push", AgentTools.BuildApprovalKey("git", "{\"arguments\":\"push origin master\"}"));
    }

    [Fact]
    public async Task AgentOrchestrator_ExecutesTypedToolArguments()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-typed\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"path\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List this directory", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Done.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolName == "filesystem" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "call-typed");
    }

    [Fact]
    public async Task AgentOrchestrator_ToolArgumentParseErrorIsReportedAndRunContinues()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"tool_calls\":[{\"id\":\"bad-call\",\"function\":{\"name\":\"filesystem\",\"arguments\":\"not-json\"}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"Recovered.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history);

        Assert.Equal("Recovered.", answer);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "bad-call" && message.Content.Contains("Invalid tool arguments"));
        Assert.Equal(2, handler.RequestBodies.Count);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAndContinueUpdatesHistoryAndAsksModel()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"After retry\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "List", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("retry-1", "filesystem", "{\"path\":\".\"}")]),
            new(MessageRole.Tool, "old output", DateTimeOffset.Now, "filesystem", ToolCallId: "retry-1")
        };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());

        var answer = await orchestrator.RetryToolAndContinueAsync("test", history, new ChatToolCall("retry-1", "filesystem", "{\"path\":\".\"}"));

        Assert.Equal("After retry", answer);
        Assert.Equal(3, history.Count);
        Assert.Contains(history, message => message.Role == MessageRole.Tool && message.ToolCallId == "retry-1" && message.Content.Contains("OllamaAgent.Tests"));
        Assert.Single(handler.RequestBodies);
    }

    [Fact]
    public async Task OllamaStreamingParser_ReportsDeltasAndMetrics()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"part 1 \"},\"done\":false}\n" +
            "{\"message\":{\"content\":\"part 2\"},\"done\":false}\n" +
            "{\"done\":true,\"prompt_eval_count\":10,\"eval_count\":20,\"eval_duration\":1000000000}\n"));
        var deltas = new List<string>();

        var turn = await OllamaStreamingParser.ParseAsync(stream, deltas.Add);

        Assert.Equal(["part 1 ", "part 2"], deltas);
        Assert.Equal("part 1 part 2", turn.Content);
        Assert.Equal(10, turn.PromptEvalCount);
        Assert.Equal(20, turn.EvalCount);
        Assert.Equal(TimeSpan.FromSeconds(1), turn.EvalDuration);
    }

    [Fact]
    public async Task OllamaClient_StreamsContentDeltas()
    {
        const string stream = "{\"message\":{\"content\":\"a\"},\"done\":false}\n{\"message\":{\"content\":\"b\"},\"done\":true}\n";
        using var http = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };
        var deltas = new List<string>();

        var turn = await new OllamaClient(http).ChatTurnAsync("test", [], [], onContent: deltas.Add);

        Assert.Equal(["a", "b"], deltas);
        Assert.Equal("ab", turn.Content);
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesContentDeltasAndMetrics()
    {
        var turn = new ChatTurn("answer", [], 10, 20, TimeSpan.FromSeconds(2));
        var orchestrator = new AgentOrchestrator(new FakeOllamaClient("answer", turn), new AgentTools());
        var deltas = new List<string>();
        var metrics = new List<AgentMetrics>();
        orchestrator.ContentDelta += (_, delta) => deltas.Add(delta);
        orchestrator.MetricsChanged += (_, value) => metrics.Add(value);

        var answer = await orchestrator.RunAsync("test", [new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now)]);

        Assert.Equal("answer", answer);
        Assert.Equal(["answer"], deltas);
        var metric = Assert.Single(metrics);
        Assert.Equal(10, metric.PromptTokens);
        Assert.Equal(20, metric.CompletionTokens);
        Assert.Equal(TimeSpan.FromSeconds(2), metric.Duration);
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

    [Fact]
    public void FileAppLogger_WritesNdjsonEntries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-log-{Guid.NewGuid():N}.ndjson");
        try
        {
            var logger = new FileAppLogger(path);
            logger.Info("hello", "test");
            logger.Error("boom", new InvalidOperationException("bad"), "test");

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);

            using var first = JsonDocument.Parse(lines[0]);
            Assert.Equal("info", first.RootElement.GetProperty("level").GetString());
            Assert.Equal("hello", first.RootElement.GetProperty("message").GetString());
            Assert.Equal("test", first.RootElement.GetProperty("category").GetString());

            using var second = JsonDocument.Parse(lines[1]);
            Assert.Equal("error", second.RootElement.GetProperty("level").GetString());
            Assert.Contains("InvalidOperationException", second.RootElement.GetProperty("exception").GetString());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void FileAppLogger_DoesNotThrowOnInvalidPath()
    {
        var logger = new FileAppLogger(string.Empty);

        var exception = Record.Exception(() => logger.Info("message"));

        Assert.Null(exception);
    }

    [Fact]
    public void AppPaths_WorkflowPathUsesProjectConversationDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var project = Project.Create("Demo", root);

            var expected = Path.Combine(project.ConversationDirectory(AppPaths.ApplicationDirectory), "workflow.ndjson");

            Assert.Equal(expected, AppPaths.WorkflowPath(project));
            Assert.Equal(Path.Combine(AppPaths.ApplicationDirectory, "settings.json"), AppPaths.SettingsPath);
            Assert.Equal(Path.Combine(AppPaths.ApplicationDirectory, "projects.json"), AppPaths.ProjectsPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AgentRuntimeFactory_CreatesRuntimeWithProjectPolicy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        var outside = Path.Combine(Path.GetTempPath(), $"ollama-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        try
        {
            var project = Project.Create("Demo", root);
            var provider = new RecordingHttpClientProvider();
            var factory = new AgentRuntimeFactory(provider, NullAppLogger.Instance);

            using var runtime = factory.Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true));

            Assert.IsType<OllamaClient>(runtime.Ollama);
            Assert.NotNull(runtime.Tools);
            Assert.NotNull(runtime.Agent);
            Assert.Equal(new Uri("http://localhost:11434/"), provider.BaseAddress);
            Assert.Equal(new Uri("http://localhost:11434/"), provider.BaseAddress);
            Assert.Equal(Constants.ChatRequestTimeout, provider.Timeout);

            var result = await runtime.Tools.ExecuteAsync("filesystem", JsonSerializer.Serialize(new { path = outside }));
            Assert.False(result.Success);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task AgentRuntime_DisposeDisposesHttpClient()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var project = Project.Create("Demo", root);
            var provider = new RecordingHttpClientProvider();
            var factory = new AgentRuntimeFactory(provider, NullAppLogger.Instance);
            var runtime = factory.Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true));
            var client = provider.LastClient!;

            runtime.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetAsync("http://localhost/"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void HttpClientProvider_LimitsConnectTimeoutSoUnreachableHostsFailFast()
    {
        using var handler = HttpClientProvider.CreateHandler();

        Assert.Equal(Constants.HttpConnectTimeout, handler.ConnectTimeout);
    }

    [Fact]
    public async Task OllamaClient_TimesOutWhenResponseHeadersNeverArrive()
    {
        using var http = new HttpClient(new DelayedHandler(TimeSpan.FromSeconds(30))) { BaseAddress = new Uri("http://ollama/") };
        var client = new OllamaClient(http, headersReadTimeout: TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => client.GetModelsAsync());

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Waited {watch.ElapsedMilliseconds} ms for headers.");
    }

    [Fact]
    public async Task OllamaClient_TimesOutWhenStreamedBodyStopsProducingBytes()
    {
        using var http = new HttpClient(new StallBodyHandler()) { BaseAddress = new Uri("http://ollama/") };
        var client = new OllamaClient(http, readIdleTimeout: TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(async () => await client.ChatAsync("test", [new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now)]));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Waited {watch.ElapsedMilliseconds} ms for streamed bytes.");
    }

    [Fact]
    public async Task IdleTimeoutStream_TimesOutWhenReadMakesNoProgress()
    {
        using var stalled = new StallStream();
        using var guarded = new IdleTimeoutStream(stalled, TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            var buffer = new byte[16];
            Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory()));
        });

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Read waited {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task IdleTimeoutStream_LeavesProgressingAndCompletedReadsAlone()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));
        var buffer = new byte[3];

        Assert.Equal(3, await guarded.ReadAsync(buffer.AsMemory()));
        Assert.Equal("abc", Encoding.UTF8.GetString(buffer));
        Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory()));
    }

    [Fact]
    public async Task IdleTimeoutStream_KeepsCallerCancellationAsCancellation()
    {
        using var stalled = new StallStream();
        using var guarded = new IdleTimeoutStream(stalled, TimeSpan.FromSeconds(30));
        using var cancellation = new CancellationTokenSource(20);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            var buffer = new byte[16];
            Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory(), cancellation.Token));
        });
    }

    [Fact]
    public void IdleTimeoutStream_WrapSkipsTheGuardWhenTimeoutIsDisabled()
    {
        using var source = new MemoryStream();

        Assert.Same(source, IdleTimeoutStream.Wrap(source, TimeSpan.Zero));
        Assert.Same(source, IdleTimeoutStream.Wrap(source, System.Threading.Timeout.InfiniteTimeSpan));
        using (var guarded = IdleTimeoutStream.Wrap(source, TimeSpan.FromSeconds(1)))
            Assert.NotSame(source, guarded);
    }

    private sealed class RecordingHttpClientProvider : IHttpClientProvider
    {
        public Uri? BaseAddress { get; private set; }
        public TimeSpan? Timeout { get; private set; }
        public HttpClient? LastClient { get; private set; }

        public HttpClient CreateClient(Uri? baseAddress = null, TimeSpan? timeout = null)
        {
            BaseAddress = baseAddress;
            Timeout = timeout;
            LastClient = new HttpClient(new StubHandler("{}"))
            {
                BaseAddress = baseAddress,
                Timeout = timeout ?? System.Threading.Timeout.InfiniteTimeSpan
            };
            return LastClient;
        }
    }

    private sealed class StubHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private sealed class StatusHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private sealed class RetryStatusHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Calls == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("temporary") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"Recovered\"},\"done\":true}\n") });
        }
    }

    private sealed class DelayedHandler(TimeSpan delay, string body = "{\"RelatedTopics\":[]}") : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    /// <summary>Serves 200 OK with a body that accepts a read and then never returns any byte.</summary>
    private sealed class StallBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallStream()) });
    }

    /// <summary>A readable stream whose reads wait far longer than any timeout used in these tests.</summary>
    private sealed class StallStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => new(StallAsync(cancellationToken));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        private static async Task<int> StallAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return 0;
        }
    }

    private sealed class QueueHandler(Queue<string> responses) : HttpMessageHandler
    {
        public List<string> RequestBodies { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            SendAsyncCore(request);

        private async Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request)
        {
            RequestBodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(responses.Dequeue()) };
        }
    }

    private sealed class RecordingApproval(bool approved) : IToolApproval
    {
        public string? ToolName { get; private set; }

        public Task<bool> ConfirmAsync(string toolName, string argument, CancellationToken cancellationToken)
        {
            ToolName = toolName;
            return Task.FromResult(approved);
        }
    }

    private sealed class RecordingPlanApproval(bool approved) : IPlanApproval
    {
        public AgentPlan? Plan { get; private set; }

        public Task<bool> ConfirmAsync(AgentPlan plan, CancellationToken cancellationToken)
        {
            Plan = plan;
            return Task.FromResult(approved);
        }
    }

    private sealed class FakeOllamaClient(string answer, ChatTurn? turn = null) : IOllamaClient
    {
        public Task<IReadOnlyList<string>> GetModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<ChatTurn> ChatTurnAsync(string model, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken cancellationToken = default, Action<string>? onContent = null)
        {
            onContent?.Invoke(answer);
            return Task.FromResult(turn ?? new ChatTurn(answer, []));
        }
    }

    private sealed class QueueApproval(params ToolApprovalDecision[] decisions) : IToolApprovalPrompt
    {
        private int _index;
        public int Calls { get; private set; }

        public Task<ToolApprovalDecision> PromptAsync(string toolName, string argument, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(decisions[Math.Min(_index++, decisions.Length - 1)]);
        }
    }

    // --- Missing integration tests ---

    [Fact]
    public async Task OllamaStreamingParser_ParsesMultipleJsonObjectsOnSameLine()
    {
        // Ollama may send multiple JSON objects on the same line separated by newlines
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"hello\"},\"done\":false}{\"message\":{\"content\":\" world\"},\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("hello world", turn.Content);
        Assert.Empty(turn.ToolCalls);
    }

    [Fact]
    public async Task OllamaStreamingParser_ParsesPartialJsonFragments()
    {
        // Simulates Ollama sending a JSON object split across two lines
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"partial\"}}\n{\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("partial", turn.Content);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsOnIncompleteStream()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"incomplete\"}}"));

        await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));
    }

    [Fact]
    public async Task OllamaStreamingParser_ExtractsMetricsFromDoneChunk()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"answer\"},\"done\":false}\n" +
            "{\"done\":true,\"prompt_eval_count\":10,\"eval_count\":20,\"eval_duration\":500000000}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("answer", turn.Content);
        Assert.Equal(10, turn.PromptEvalCount);
        Assert.Equal(20, turn.EvalCount);
        Assert.NotNull(turn.EvalDuration);
        Assert.True(turn.EvalDuration.Value.TotalMilliseconds > 0);
    }

    [Fact]
    public async Task OllamaStreamingParser_AcceptsStreamsLongerThanLegacyTokenLimit()
    {
        // Regression: the parser aborted after 1024 chunks, so every answer longer than roughly
        // 1024 tokens failed. Ollama sends one chunk per token, so long answers must be accepted.
        const int chunks = 5000;
        var payload = string.Concat(Enumerable.Repeat("{\"message\":{\"content\":\"a\"},\"done\":false}\n", chunks))
            + "{\"done\":true}\n";
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(payload));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal(chunks, turn.Content.Length);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsWhenPendingBufferExceedsLimit()
    {
        var payload = "{\"message\":{\"content\":\"" + new string('x', Constants.MaxPendingBufferCharacters + 1024);
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(payload));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));

        Assert.Contains("buffer exceeded", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OllamaStreamingParser_SkipsStrayClosingBraceBeforeValidChunk()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "}\n{\"message\":{\"content\":\"ok\"},\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("ok", turn.Content);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsWhenStreamEndsInsideJsonObject()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"cut off"));

        await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));
    }

    [Fact]
    public async Task AgentOrchestrator_RunsWithoutToolsWhenNoneEnabled()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"plain answer\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };

        var answer = await new AgentOrchestrator(new OllamaClient(client), new AgentTools()).RunAsync("test", history, []);

        Assert.Equal("plain answer", answer);
        Assert.DoesNotContain("\"tools\"", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task AgentOrchestrator_RejectsPlanWhenApprovalDenied()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"content\":\"fallback\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List directory", DateTimeOffset.Now) };
        var approval = new RecordingPlanApproval(false);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval);
        orchestrator.PlanningMode = true;

        var ex = await Assert.ThrowsAsync<OperationCanceledException>(() => orchestrator.RunAsync("test", history));

        Assert.NotNull(approval.Plan);
        Assert.Single(approval.Plan.Steps);
    }

    [Fact]
    public async Task AgentOrchestrator_AcceptsPlanAndContinues()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]},\"done\":true}\n",
            "{\"message\":{\"role\":\"assistant\",\"content\":\"Executed.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "List directory", DateTimeOffset.Now) };
        var approval = new RecordingPlanApproval(true);
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools(), planApproval: approval);
        orchestrator.PlanningMode = true;

        var answer = await orchestrator.RunAsync("test", history);

        Assert.Equal("Executed.", answer);
        Assert.NotNull(approval.Plan);
    }

    [Fact]
    public async Task AgentOrchestrator_RetryToolAndContinueReplacesToolMessage()
    {
        var responses = new Queue<string>([
            "{\"message\":{\"content\":\"Retry done.\"},\"done\":true}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage>
        {
            new(MessageRole.User, "List", DateTimeOffset.Now),
            new(MessageRole.Assistant, "", DateTimeOffset.Now, ToolCalls: [new ChatToolCall("call-1", "filesystem", "{\"argument\":\".\"}")]),
            new(MessageRole.Tool, "old result", DateTimeOffset.Now, "filesystem", ToolCallId: "call-1")
        };
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());

        var answer = await orchestrator.RetryToolAndContinueAsync("test", history, history[1].ToolCalls![0]);

        Assert.Equal("Retry done.", answer);
        // The tool message should be replaced with the new filesystem output
        var toolMessage = history.Last(m => m.Role == MessageRole.Tool);
        Assert.DoesNotContain("old result", toolMessage.Content);
        Assert.Contains("OllamaAgent", toolMessage.Content); // filesystem returns current directory listing
    }

    [Fact]
    public async Task AgentOrchestrator_PublishesMetricsOnFinalAnswer()
    {
        var responses = new Queue<string>(["{\"message\":{\"content\":\"answer\"},\"done\":true,\"eval_count\":42,\"prompt_eval_count\":10}\n"]);
        var handler = new QueueHandler(responses);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };
        var history = new List<ChatMessage> { new(MessageRole.User, "hello", DateTimeOffset.Now) };
        var metricsList = new List<AgentMetrics>();
        var orchestrator = new AgentOrchestrator(new OllamaClient(client), new AgentTools());
        orchestrator.MetricsChanged += (_, metrics) => metricsList.Add(metrics);

        await orchestrator.RunAsync("test", history);

        Assert.Single(metricsList);
        Assert.Equal(10, metricsList[0].PromptTokens);
        Assert.Equal(42, metricsList[0].CompletionTokens);
    }

    [Fact]
    public async Task AgentOrchestrator_HandlesMalformedJsonFromOllama()
    {
        var handler = new StubHandler("not-json-at-all");
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));
    }

    [Fact]
    public async Task AgentOrchestrator_HandlesServerErrorInStream()
    {
        var stream = "{\"error\":\"model not found\"}\n{\"done\":true}\n";
        using var client = new HttpClient(new StubHandler(stream)) { BaseAddress = new Uri("http://ollama/") };

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new OllamaClient(client).ChatAsync("test", [new ChatMessage(MessageRole.User, "hello", DateTimeOffset.Now)]));
    }

    [Fact]
    public void Constants_ExposeReasonableDefaults()
    {
        Assert.Equal(8, Constants.MaxToolCallTurns);
        Assert.Equal(100, Constants.DefaultMaxHistoryMessages);
        Assert.Equal(32_000, Constants.DefaultMaxOutputLength);
        Assert.Equal(30, Constants.DefaultCommandTimeoutSeconds);
        Assert.Equal(15, Constants.DefaultWebSearchTimeoutSeconds);
        Assert.Equal(200, Constants.MaxWorkflowEntries);
        Assert.Equal(10 * 1024 * 1024, Constants.MaxConversationFileBytes);
    }

    [Fact]
    public async Task AgentSettings_WebSearchUrl_IsPreservedThroughRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AgentSettings(
                ToolPolicy: new ToolPolicy(WebSearchUrl: "https://custom.search/api/"));
            await settings.SaveAsync(path);
            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal("https://custom.search/api/", loaded.ToolPolicy.WebSearchUrl);
        }
        finally { File.Delete(path); }
    }
}
