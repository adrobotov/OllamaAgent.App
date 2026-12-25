namespace OllamaAgent.App;

/// <summary>
/// Window-hosted operations that the main view model delegates to the view: modal prompts, file pickers,
/// clipboard access, secondary dialogs and the tool/plan approval prompts.
/// </summary>
/// <remarks>
/// Keeping these behind an interface lets the view model stay free of Avalonia types and be constructed
/// without a UI host.
/// </remarks>
public interface IUiInteraction
{
    /// <summary>Posts <paramref name="action"/> to the UI thread.</summary>
    void Post(Action action);

    /// <summary>Shows a single-line text prompt; returns the entered text or <c>null</c> when cancelled.</summary>
    Task<string?> PromptAsync(string title, string initial);

    /// <summary>Asks for a save location; returns the chosen path or <c>null</c> when cancelled.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName);

    /// <summary>Asks for a file to open; returns the chosen path or <c>null</c> when cancelled.</summary>
    Task<string?> PickOpenFileAsync();

    /// <summary>Asks for image files to attach; returns their paths or an empty list when cancelled.</summary>
    Task<IReadOnlyList<string>> PickImagesAsync();

    /// <summary>Asks for text files to attach; returns their paths or an empty list when cancelled.</summary>
    Task<IReadOnlyList<string>> PickTextFilesAsync();

    /// <summary>Copies <paramref name="text"/> to the clipboard.</summary>
    Task CopyToClipboardAsync(string text);

    /// <summary>Opens <paramref name="uri"/> in the user's default browser or file manager.</summary>
    Task OpenUriAsync(Uri uri);


    /// <summary>Shows the details of one workflow journal entry.</summary>
    Task ShowWorkflowAsync(WorkflowEntry entry);

    /// <summary>Shows the new-project dialog; returns the created project or <c>null</c> when cancelled.</summary>
    Task<Project?> CreateProjectAsync();

    /// <summary>
    /// Shows the settings dialog; returns true when the user saved. <paramref name="loadModels"/> queries an
    /// arbitrary address so the dialog can list the models of the server being typed, not of the one the
    /// application is currently connected to. <paramref name="mcpServers"/> is the current MCP configuration
    /// and <paramref name="saveMcp"/> writes the edited one back.
    /// </summary>
    Task<bool> ShowSettingsAsync(AgentSettings settings, IReadOnlyList<Project> projects, IReadOnlyList<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels, IReadOnlyList<McpServerConfig>? mcpServers = null, Func<IReadOnlyList<McpServerConfig>, Task>? saveMcp = null);

    /// <summary>Approval prompt used for gated tool calls.</summary>
    IToolApprovalPrompt ApprovalPrompt { get; }

    /// <summary>Confirmation prompt used when planning mode is enabled.</summary>
    IPlanApproval PlanApproval { get; }
}
