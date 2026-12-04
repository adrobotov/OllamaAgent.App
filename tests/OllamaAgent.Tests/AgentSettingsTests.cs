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
}
