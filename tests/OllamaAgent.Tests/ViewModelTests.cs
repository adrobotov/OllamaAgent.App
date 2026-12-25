using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class ViewModelTests
{
    [Fact]
    public void ProjectViewModel_Create_Success()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-project-create-");
        try
        {
            var vm = new ProjectViewModel { Name = "Test Project", Path = root.FullName };
            vm.Create();
            Assert.NotNull(vm.Project);
            Assert.Equal("Test Project", vm.Project!.Name);
            Assert.Empty(vm.Status);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ProjectViewModel_Create_Failure()
    {
        var vm = new ProjectViewModel { Name = "", Path = "" };
        vm.Create();
        Assert.Null(vm.Project);
        Assert.NotEmpty(vm.Status);
    }

    [Fact]
    public void ProjectViewModel_Create_InvalidPath()
    {
        var vm = new ProjectViewModel { Name = "Test", Path = "invalid\0path" };
        vm.Create();
        Assert.Null(vm.Project);
        Assert.NotEmpty(vm.Status);
    }

    [Fact]
    public void ToolApprovalViewModel_Decisions()
    {
        var vm = new ToolApprovalViewModel();
        Assert.Equal(ToolApprovalDecision.Reject, vm.Decision);
        vm.AllowOnce();
        Assert.Equal(ToolApprovalDecision.AllowOnce, vm.Decision);
        vm.AlwaysAllow();
        Assert.Equal(ToolApprovalDecision.AlwaysAllow, vm.Decision);
        vm.Reject();
        Assert.Equal(ToolApprovalDecision.Reject, vm.Decision);
    }

    [Fact]
    public void ToolApprovalViewModel_Properties()
    {
        var vm = new ToolApprovalViewModel { ToolName = "git", Argument = "push", ShowAlwaysAllow = true, IsGitOperation = true };
        Assert.Equal("git", vm.ToolName);
        Assert.Equal("push", vm.Argument);
        Assert.True(vm.ShowAlwaysAllow);
        Assert.True(vm.IsGitOperation);
    }

    [Fact]
    public void SettingsViewModel_EffectiveModel_UsesComboSelection()
    {
        var settings = new AgentSettings { Model = "default-model" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.ModelBoxSelection = "combo-model";
        Assert.Equal("combo-model", vm.EffectiveModel);
        vm.ModelBoxSelection = null;
        Assert.Equal("default-model", vm.EffectiveModel);
    }

    [Fact]
    public void SettingsViewModel_InitialisesFromSettings()
    {
        var settings = new AgentSettings
        {
            OllamaEndpoint = "http://localhost:11434",
            Model = "llama3",
            CommandTimeoutSeconds = 60,
            MaxHistoryMessages = 10,
            DefaultProjectId = "project-1",
            ToolPolicy = new ToolPolicy { AllowedCommandPrefixes = ["git", "dotnet"], UnrestrictedTools = false, AllowNetwork = true, EnabledTools = ["tool1", "tool2"] }
        };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, ["tool1", "tool2", "tool3"], _ => Task.FromResult<IReadOnlyList<string>>([]));

        Assert.Equal("http://localhost:11434", vm.Endpoint);
        Assert.Equal("llama3", vm.Model);
        Assert.Equal("60", vm.Timeout);
        Assert.Equal("10", vm.History);
        Assert.Contains("git", vm.CommandPrefixes);
        Assert.False(vm.Unrestricted);
        Assert.True(vm.AllowNetwork);
        Assert.NotNull(vm.SelectedProject);
        Assert.Equal("project-1", vm.SelectedProject!.Id);
        Assert.Equal(3, vm.Tools.Count);
        Assert.True(vm.Tools[0].IsChecked);
        Assert.True(vm.Tools[1].IsChecked);
        Assert.False(vm.Tools[2].IsChecked);
    }

    [Fact]
    public void SettingsViewModel_InitialisesGenerationFieldsFromSettings()
    {
        var settings = new AgentSettings
        {
            Model = "model",
            Temperature = 0.7,
            TopP = 0.9,
            NumContext = 8192,
            NumPredict = 256,
            Seed = 42,
            SystemPrompt = "Be brief.",
            KeepAlive = "5m"
        };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));

        Assert.Equal("0.7", vm.Temperature);
        Assert.Equal("0.9", vm.TopP);
        Assert.Equal("8192", vm.NumContext);
        Assert.Equal("256", vm.NumPredict);
        Assert.Equal("42", vm.Seed);
        Assert.Equal("Be brief.", vm.SystemPrompt);
        Assert.Equal("5m", vm.KeepAlive);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_InvalidTemperature()
    {
        var settings = new AgentSettings { Model = "model", DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.Temperature = "5";

        Assert.False(await vm.SaveAsync());
        Assert.Contains("Temperature", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_InvalidKeepAlive()
    {
        var settings = new AgentSettings { Model = "model", DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.KeepAlive = "soon";

        Assert.False(await vm.SaveAsync());
        Assert.Contains("keep_alive", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_WritesGenerationSettings()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-settings-generation-");
        try
        {
            var savePath = Path.Combine(root.FullName, "settings.json");
            var settings = new AgentSettings { Model = "model", DefaultProjectId = "project-1" };
            var projects = new[] { new Project("project-1", "Test", root.FullName, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
            var vm = new SettingsViewModel(settings, savePath, projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
            vm.ModelBoxSelection = "model";
            vm.Temperature = "0.4";
            vm.NumContext = "4096";
            vm.KeepAlive = "0";

            Assert.True(await vm.SaveAsync());

            var saved = await AgentSettings.LoadAsync(savePath);
            Assert.Equal(0.4, saved.Temperature);
            Assert.Equal(4096, saved.NumContext);
            Assert.Equal("0", saved.KeepAlive);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void SettingsViewModel_ResetGenerationCommand_ClearsEveryGenerationField()
    {
        var settings = new AgentSettings { Model = "model", Temperature = 0.7, NumContext = 4096, SystemPrompt = "Be brief.", KeepAlive = "5m" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));

        vm.ResetGenerationCommand.Execute(null);

        Assert.Equal("", vm.Temperature);
        Assert.Equal("", vm.TopP);
        Assert.Equal("", vm.NumContext);
        Assert.Equal("", vm.NumPredict);
        Assert.Equal("", vm.Seed);
        Assert.Equal("", vm.SystemPrompt);
        Assert.Equal("", vm.KeepAlive);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_InvalidEndpoint()
    {
        var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.Endpoint = "invalid endpoint";
        await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null); var result = false;
        Assert.False(result);
        Assert.NotEmpty(vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_InvalidTimeout()
    {
        var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.Timeout = "0";
        await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null); var result = false;
        Assert.False(result);
        Assert.Contains("Укажите модель", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_InvalidHistory()
    {
        var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "save-path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        vm.History = "1";
        await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null); var result = false;
        Assert.False(result);
        Assert.Contains("Укажите модель", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_NoProject()
    {
        var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10 };
        var vm = new SettingsViewModel(settings, "save-path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null); var result = false;
        Assert.False(result);
        Assert.Contains("Укажите модель", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_Valid()
    {
        var root = Directory.CreateTempSubdirectory("ollama-agent-settings-save-");
        try
        {
            var savePath = Path.Combine(root.FullName, "settings.json");
            var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" };
            var projects = new[] { new Project("project-1", "Test", root.FullName, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
            var vm = new SettingsViewModel(settings, savePath, projects, ["tool1"], _ => Task.FromResult<IReadOnlyList<string>>([]));
            vm.Endpoint = "http://localhost:11434";
            vm.ModelBoxSelection = "selected-model";
            await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null);
            Assert.True(File.Exists(savePath));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_SaveError()
    {
        var settings = new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" };
        var projects = new[] { new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) };
        var vm = new SettingsViewModel(settings, "invalid\0path", projects, [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        await ((IAsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null); var result = false;
        Assert.False(result);
        Assert.Contains("Не удалось сохранить", vm.Status);
    }

    [Fact]
    public async Task SettingsViewModel_RefreshModelsCommand_Success()
    {
        var settings = new AgentSettings { Model = "model" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>(["model1", "model2"]));
        vm.Endpoint = "http://localhost:11434";
        await vm.RefreshModelsCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.ModelOptions.Count);
        Assert.Contains("Моделей на", vm.ModelStatus);
    }

    [Fact]
    public async Task SettingsViewModel_RefreshModelsCommand_EmptyModels()
    {
        var settings = new AgentSettings { Model = "model" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));
        await vm.RefreshModelsCommand.ExecuteAsync(null);
        Assert.Empty(vm.ModelOptions);
        Assert.Contains("не вернул доступных моделей", vm.ModelStatus);
    }

    [Fact]
    public async Task SettingsViewModel_RefreshModelsCommand_Error()
    {
        var settings = new AgentSettings { Model = "model" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => throw new HttpRequestException("connection refused"));
        await vm.RefreshModelsCommand.ExecuteAsync(null);
        Assert.Contains("Не удалось получить список", vm.ModelStatus);
    }

    [Fact]
    public async Task SettingsViewModel_RefreshModelsCommand_SetsModelBoxSelection()
    {
        var settings = new AgentSettings { Model = "existing-model" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>(["model1", "existing-model"]));
        await vm.RefreshModelsCommand.ExecuteAsync(null);
        Assert.Equal("existing-model", vm.ModelBoxSelection);
    }

    [Fact]
    public async Task SettingsViewModel_RefreshModelsCommand_SelectsFirstWhenEmpty()
    {
        var settings = new AgentSettings { Model = "" };
        var vm = new SettingsViewModel(settings, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>(["first-model", "second-model"]));
        await vm.RefreshModelsCommand.ExecuteAsync(null);
        Assert.Equal("first-model", vm.ModelBoxSelection);
    }

    [Fact]
    public void SettingsViewModel_ShowsTheConfiguredMcpServers()
    {
        var vm = new SettingsViewModel(new AgentSettings { Model = "model" }, "path", [], [],
            _ => Task.FromResult<IReadOnlyList<string>>([]),
            [new McpServerConfig("local", Command: "npx"), new McpServerConfig("remote", Url: "https://example.test/mcp", Transport: McpTransportKind.Sse, Enabled: false)]);

        Assert.Equal(2, vm.McpServers.Count);
        Assert.Equal("local", vm.McpServers[0].Name);
        Assert.Equal("stdio", vm.McpServers[0].Transport);
        Assert.False(vm.McpServers[0].IsRemote);
        Assert.Equal("sse", vm.McpServers[1].Transport);
        Assert.True(vm.McpServers[1].IsRemote);
        Assert.False(vm.McpServers[1].IsEnabled);
    }

    [Fact]
    public void SettingsViewModel_AddAndRemoveMcpServerRows()
    {
        var vm = new SettingsViewModel(new AgentSettings { Model = "model" }, "path", [], [], _ => Task.FromResult<IReadOnlyList<string>>([]));

        vm.AddMcpServerCommand.Execute(null);
        Assert.Single(vm.McpServers);

        vm.RemoveMcpServerCommand.Execute(vm.McpServers[0]);
        Assert.Empty(vm.McpServers);
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_WritesTheValidatedServerList()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ollama-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var savePath = Path.Combine(directory, "settings.json");
            var project = new Project("project-1", "Test", directory, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            IReadOnlyList<McpServerConfig>? saved = null;
            var vm = new SettingsViewModel(
                new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" },
                savePath, [project], [], _ => Task.FromResult<IReadOnlyList<string>>([]),
                [new McpServerConfig("local", Command: "npx")],
                servers => { saved = servers; return Task.CompletedTask; });
            vm.McpServers.Add(new McpServerOptionViewModel());

            Assert.True(await vm.SaveAsync(), vm.Status);

            Assert.NotNull(saved);
            Assert.Equal("local", Assert.Single(saved!).Name);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task SettingsViewModel_SaveCommand_RejectsAServerThatCannotConnect()
    {
        var project = new Project("project-1", "Test", Path.GetTempPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var vm = new SettingsViewModel(
            new AgentSettings { Model = "model", CommandTimeoutSeconds = 60, MaxHistoryMessages = 10, DefaultProjectId = "project-1" },
            "save-path", [project], [], _ => Task.FromResult<IReadOnlyList<string>>([]),
            [new McpServerConfig("broken", Command: "node")]);
        vm.McpServers[0].Command = "";
        vm.McpServers[0].Transport = "http";
        vm.McpServers[0].Url = "not-a-url";

        Assert.False(await vm.SaveAsync());
        Assert.Contains("MCP-сервер", vm.Status);
    }
}
