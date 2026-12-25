using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Writes the MCP server list edited in the settings dialog back to the application-wide file.</summary>
    private static Task SaveMcpAsync(IReadOnlyList<McpServerConfig> servers)
        => McpConfigStore.SaveAsync(AppPaths.McpConfigPath, servers);

    /// <summary>
    /// Connects the configured MCP servers in the background. Starting a stdio server can take seconds, so
    /// the window must not wait for it: the tool list simply appears when the connection is ready.
    /// </summary>
    private async Task ConnectMcpServersAsync()
    {
        if (_mcpBridge is null) return;
        try
        {
            var configs = await McpConfigStore.LoadAsync(AppPaths.McpConfigPath, AppPaths.ProjectMcpConfigPath(_project));
            await _mcpBridge.LoadAsync(configs, _settings.CreateToolPolicy());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
        {
            _logger.Error("MCP configuration failed to load", ex, "mcp");
        }
    }

    [RelayCommand]
    private async Task SettingsAsync()
    {
        try
        {
            var settings = await AgentSettings.LoadAsync(SettingsPath);
            var projects = await ProjectStore.LoadAsync(ProjectsPath);
            var servers = await McpConfigStore.LoadAsync(AppPaths.McpConfigPath, AppPaths.ProjectMcpConfigPath(_project));
            if (!await _ui.ShowSettingsAsync(settings.Validate(), projects, _tools.Names, LoadModelsFromAsync, servers, SaveMcpAsync)) return;

            // The saved file is the source of truth again, so the live runtime is rebuilt instead of asking
            // the user to restart: the old client kept talking to the previous address after a save.
            var updated = (await AgentSettings.LoadAsync(SettingsPath)).Validate(out var endpointWarning);
            var endpointChanged = !string.Equals(updated.OllamaEndpoint, _settings.OllamaEndpoint, StringComparison.OrdinalIgnoreCase);
            // The model and the default project do not live in the runtime, so they are excluded from the
            // comparison: changing them must not tear down a live client, while changing generation
            // parameters, the system prompt or any tool policy setting rebuilds the runtime.
            var runtimeChanged = endpointChanged
                || (updated with { Model = _settings.Model, DefaultProjectId = _settings.DefaultProjectId }) != _settings;
            _settings = updated;
            _configuredModel = updated.Model;
            if (runtimeChanged) CreateRuntime(_project);
            else UpdateToolsList();
            await LoadModelsAsync();
            await ConnectMcpServersAsync();

            var notice = endpointWarning is not null
                ? UiText.Format("Strings.EndpointRejected", "Сохранённый адрес Ollama не принят ({0}). Используется адрес по умолчанию: {1}.", endpointWarning, OllamaEndpoint)
                : endpointChanged
                    ? UiText.Format("Strings.SettingsSavedReconnected", "Настройки сохранены, соединение пересоздано ({0}).", OllamaEndpoint)
                    : UiText.Get("Strings.SettingsSaved", "Настройки сохранены.");
            await AddMessageAsync(new(MessageRole.Assistant, notice, DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            _logger.Error("Settings dialog failed", ex, "ui");
            await AddMessageAsync(new(MessageRole.Tool, UiText.Format("Strings.SettingsError", "Ошибка настроек: {0}", ex.Message), DateTimeOffset.Now));
        }
    }

    /// <summary>
    /// Loads models from the address currently typed in the settings dialog. The dialog cannot reuse the
    /// live client for this, because that client still points at the previous endpoint - and when that one
    /// is already down, its empty model list blocks saving the new address.
    /// </summary>
    private async Task<IReadOnlyList<string>> LoadModelsFromAsync(string endpoint)
    {
        if (!OllamaAddress.TryNormalize(endpoint, out var normalized, out var error)) throw new FormatException(error);
        using var http = _httpClientProvider.CreateClient(new Uri(normalized), Constants.HttpResponseHeadersReadTimeout);
        return await new OllamaClient(http, _logger).GetModelsAsync();
    }
}
