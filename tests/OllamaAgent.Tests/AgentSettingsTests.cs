using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentSettingsTests
{
    [Fact]
    public void AgentSettings_SelectAvailableModel_PrefersConfiguredModel()
    {
        var selected = AgentSettings.SelectAvailableModel(["llama3.2", "qwen2.5"], "QWEN2.5");

        Assert.Equal("qwen2.5", selected);
    }

    [Fact]
    public void AgentSettings_Equals_ComparesToolPolicyListsByContent()
    {
        var settings = new AgentSettings(ToolPolicy: new ToolPolicy(EnabledTools: ["filesystem", "file_read"]));
        var reloaded = new AgentSettings(ToolPolicy: new ToolPolicy(EnabledTools: ["filesystem", "file_read"]));
        var different = new AgentSettings(ToolPolicy: new ToolPolicy(EnabledTools: ["filesystem"]));

        Assert.Equal(settings, reloaded);
        Assert.NotEqual(settings, different);
    }

    [Fact]
    public void ToolPolicy_Equals_ComparesEveryField()
    {
        var policy = new ToolPolicy();

        Assert.True(policy.Equals(policy));
        Assert.True(policy.Equals(policy with { }));
        Assert.False(policy.Equals(null));
        Assert.False(policy.Equals(new ToolPolicy(AllowedDirectories: ["/tmp"])));
        Assert.False(policy.Equals(new ToolPolicy(AllowedCommandPrefixes: ["git"])));
        Assert.False(policy.Equals(new ToolPolicy(ConfirmationRequiredTools: ["command"])));
        Assert.False(policy.Equals(new ToolPolicy(MaxOutputLength: 1)));
        Assert.False(policy.Equals(new ToolPolicy(AllowNetwork: true)));
        Assert.False(policy.Equals(new ToolPolicy(UnrestrictedTools: true)));
        Assert.False(policy.Equals(new ToolPolicy(WebSearchUrl: "https://example.com")));
        Assert.False(policy.Equals(new ToolPolicy(RequireApprovalForMcp: false)));
        Assert.False(policy.Equals(new ToolPolicy(AllowRemoteMcp: true)));
        Assert.False(policy.Equals(new ToolPolicy(McpToolTimeoutSeconds: 1)));
        Assert.False(policy.Equals(new ToolPolicy { WorkingDirectory = "C:\\work" }));
        Assert.Equal(policy.GetHashCode(), policy.GetHashCode());
        Assert.NotEqual(policy.GetHashCode(), new ToolPolicy(AllowNetwork: true).GetHashCode());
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
    public void AgentSettings_ValidateReportsWhyTheEndpointWasRejected()
    {
        var validated = new AgentSettings(OllamaEndpoint: "localhost:11434").Validate(out var warning);

        Assert.Equal("http://localhost:11434/", validated.OllamaEndpoint);
        Assert.Contains("localhost:11434", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSettings_ValidateKeepsAWorkingEndpointWithoutWarning()
    {
        var validated = new AgentSettings(OllamaEndpoint: "http://192.168.1.20:11434").Validate(out var warning);

        Assert.Equal("http://192.168.1.20:11434/", validated.OllamaEndpoint);
        Assert.Null(warning);
    }

    [Fact]
    public async Task AgentSettings_CustomEndpointSurvivesLoadValidateAndSave()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            await new AgentSettings(OllamaEndpoint: "http://gpu.local:11434/").SaveAsync(path);

            var loaded = (await AgentSettings.LoadAsync(path)).Validate(out var warning);
            await loaded.SaveAsync(path);
            var reloaded = await AgentSettings.LoadAsync(path);

            Assert.Null(warning);
            Assert.Equal("http://gpu.local:11434/", loaded.OllamaEndpoint);
            Assert.Equal("http://gpu.local:11434/", reloaded.OllamaEndpoint);
        }
        finally { File.Delete(path); }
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

    [Fact]
    public async Task AgentSettings_LegacyFileWithoutVersionIsMigratedToCurrent()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            // A v1 document predates the version field and may carry an empty model.
            await File.WriteAllTextAsync(path, "{\"Model\":\"\",\"MaxHistoryMessages\":100}");

            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal(AgentSettings.CurrentSchemaVersion, loaded.SchemaVersion);
            Assert.Equal("llama3.2", loaded.Model);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentSettings_RoundTripPersistsSchemaVersion()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            await new AgentSettings().SaveAsync(path);
            var json = await File.ReadAllTextAsync(path);

            Assert.Contains($"\"SchemaVersion\": {AgentSettings.CurrentSchemaVersion}", json, StringComparison.Ordinal);
            Assert.Equal(AgentSettings.CurrentSchemaVersion, (await AgentSettings.LoadAsync(path)).SchemaVersion);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentSettings_Version2FileIsMigratedToVersion3WithGenerationDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"SchemaVersion\":2,\"Model\":\"qwen2.5\",\"MaxHistoryMessages\":50}");

            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal(3, loaded.SchemaVersion);
            Assert.Equal("qwen2.5", loaded.Model);
            Assert.Equal(50, loaded.MaxHistoryMessages);
            Assert.Null(loaded.Temperature);
            Assert.Null(loaded.TopP);
            Assert.Null(loaded.NumContext);
            Assert.Null(loaded.NumPredict);
            Assert.Null(loaded.Seed);
            Assert.Equal("", loaded.SystemPrompt);
            Assert.Equal("", loaded.KeepAlive);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AgentSettings_GenerationOptionsRoundTripThroughJson()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ollama-agent-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AgentSettings(
                Temperature: 0.7,
                TopP: 0.9,
                NumContext: 8192,
                NumPredict: 256,
                Seed: 42,
                SystemPrompt: "Answer briefly.",
                KeepAlive: "5m");
            await settings.SaveAsync(path);
            var loaded = await AgentSettings.LoadAsync(path);

            Assert.Equal(0.7, loaded.Temperature);
            Assert.Equal(0.9, loaded.TopP);
            Assert.Equal(8192, loaded.NumContext);
            Assert.Equal(256, loaded.NumPredict);
            Assert.Equal(42, loaded.Seed);
            Assert.Equal("Answer briefly.", loaded.SystemPrompt);
            Assert.Equal("5m", loaded.KeepAlive);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AgentSettings_ValidateClampsGenerationOptions()
    {
        var settings = new AgentSettings(
            Temperature: 5,
            TopP: -1,
            NumContext: 1,
            NumPredict: 0,
            Seed: -3,
            SystemPrompt: "  prompt  ",
            KeepAlive: " 5m ").Validate();

        Assert.Equal(Constants.MaxTemperature, settings.Temperature);
        Assert.Equal(Constants.MinTopP, settings.TopP);
        Assert.Equal(Constants.MinNumContext, settings.NumContext);
        Assert.Equal(Constants.MinNumPredict, settings.NumPredict);
        Assert.Equal(Constants.MinSeed, settings.Seed);
        Assert.Equal("prompt", settings.SystemPrompt);
        Assert.Equal("5m", settings.KeepAlive);
    }

    [Fact]
    public void AgentSettings_ValidateKeepsSpecialAndNumericKeepAliveValues()
    {
        Assert.Equal("0", new AgentSettings(KeepAlive: "0").Validate().KeepAlive);
        Assert.Equal("-1", new AgentSettings(KeepAlive: "-1").Validate().KeepAlive);
        Assert.Equal("300", new AgentSettings(KeepAlive: "300").Validate().KeepAlive);
        Assert.Equal("1h", new AgentSettings(KeepAlive: "1h").Validate().KeepAlive);
    }

    [Fact]
    public void AgentSettings_ValidateRejectsMalformedKeepAliveAndClampsNegativeNumPredict()
    {
        Assert.Equal("", new AgentSettings(KeepAlive: "soon").Validate().KeepAlive);
        Assert.Equal("", new AgentSettings(KeepAlive: "5x").Validate().KeepAlive);
        Assert.Equal(-1, new AgentSettings(NumPredict: -5).Validate().NumPredict);
        Assert.Equal(Constants.MaxNumPredict, new AgentSettings(NumPredict: 999_999).Validate().NumPredict);
    }

    [Fact]
    public void AgentSettings_CreateGenerationOptionsOmitsUnsetFields()
    {
        var empty = new AgentSettings().Validate().CreateGenerationOptions();

        Assert.True(empty.IsEmpty);
        Assert.Null(empty.KeepAlive);

        var configured = new AgentSettings(Temperature: 0.5, NumContext: 4096, KeepAlive: "0").Validate().CreateGenerationOptions();

        Assert.False(configured.IsEmpty);
        Assert.Equal(0.5, configured.Temperature);
        Assert.Equal(4096, configured.NumContext);
        Assert.Equal("0", configured.KeepAlive);
    }
}
