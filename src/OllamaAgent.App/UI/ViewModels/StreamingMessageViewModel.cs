using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// The transient "streaming" card shown while tokens arrive. It renders as plain text (not Markdown) so the
/// answer does not have to be re-parsed on every token.
/// </summary>
public sealed class StreamingMessageViewModel : ObservableObject
{
    private string _content = "";

    public string Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }
}
