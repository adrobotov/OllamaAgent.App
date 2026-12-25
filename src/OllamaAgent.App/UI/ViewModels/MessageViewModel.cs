using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

using OllamaAgent.App.UI;

/// <summary>
/// One rendered chat message.
/// </summary>
/// <remarks>
/// Colors and layout are selected by the view from the boolean role flags, so this type stays free of
/// Avalonia references and can be unit tested. <see cref="Content"/> is mutable so a streaming answer can
/// be appended to the same instance.
/// </remarks>
public sealed class MessageViewModel : ObservableObject
{
    private string _content;
    private bool _canEdit;
    private bool _canRegenerate;

    public MessageViewModel(ChatMessage message, ICommand copyCommand, ICommand editCommand, ICommand regenerateCommand)
    {
        Role = message.Role;
        ToolName = message.ToolName;
        _content = message.Content;
        Attachments = message.Attachments ?? [];
        Images = message.Images ?? [];
        CopyCommand = copyCommand;
        EditCommand = editCommand;
        RegenerateCommand = regenerateCommand;
    }

    public MessageRole Role { get; }

    public string? ToolName { get; }

    public IReadOnlyList<ChatAttachment> Attachments { get; }

    public IReadOnlyList<string> Images { get; }

    public bool HasAttachments => Attachments.Count > 0;

    public bool HasImages => Images.Count > 0;

    public string AttachmentsLabel => HasAttachments
        ? UiText.Format("Strings.AttachmentsLabelFormat", "Вложения: {0}", string.Join(", ", Attachments.Select(x => x.Name)))
        : "";

    public string ImagesLabel => HasImages
        ? UiText.Format("Strings.ImagesAttachedFormat", "Изображений: {0}", Images.Count)
        : "";

    public ICommand CopyCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand RegenerateCommand { get; }

    public bool IsUser => Role == MessageRole.User;

    public bool IsAssistant => Role == MessageRole.Assistant;

    public bool IsTool => Role == MessageRole.Tool;

    public bool IsSystem => Role == MessageRole.System;

    public string Header => Role switch
    {
        MessageRole.User => UiText.Get("Strings.RoleUser", "ВЫ"),
        MessageRole.Tool => UiText.Get("Strings.RoleTool", "ИНСТРУМЕНТ"),
        MessageRole.System => UiText.Get("Strings.RoleSystem", "СИСТЕМА"),
        _ => UiText.Get("Strings.RoleAssistant", "OLLAMA")
    };

    public bool HasToolName => Role == MessageRole.Tool && !string.IsNullOrWhiteSpace(ToolName);

    public string ToolLabel => HasToolName ? UiText.Format("Strings.ToolLabelFormat", "РЕЗУЛЬТАТ: {0}", ToolName) : "";

    public string Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }

    /// <summary>Whether the "edit" action applies (the last user message).</summary>
    public bool CanEdit
    {
        get => _canEdit;
        set => SetProperty(ref _canEdit, value);
    }

    /// <summary>Whether the "regenerate" action applies (the last assistant message).</summary>
    public bool CanRegenerate
    {
        get => _canRegenerate;
        set => SetProperty(ref _canRegenerate, value);
    }
}
