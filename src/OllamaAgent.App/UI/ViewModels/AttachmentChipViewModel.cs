namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// One pending attachment shown as a removable chip above the prompt input. Holds either a base64 image for
/// vision models or a text attachment inlined into the message content.
/// </summary>
public sealed class AttachmentChipViewModel(string name, bool isImage, string? imageBase64, ChatAttachment? attachment)
{
    /// <summary>File name shown on the chip.</summary>
    public string Name { get; } = name;

    /// <summary>Whether the chip represents an image attachment.</summary>
    public bool IsImage { get; } = isImage;

    /// <summary>Base64 image payload for vision models; <c>null</c> for text attachments.</summary>
    public string? ImageBase64 { get; } = imageBase64;

    /// <summary>Text attachment payload; <c>null</c> for images.</summary>
    public ChatAttachment? Attachment { get; } = attachment;
}