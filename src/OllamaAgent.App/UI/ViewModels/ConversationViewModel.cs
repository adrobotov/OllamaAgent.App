using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// Holds the identity and the message list of the conversation that is currently open.
/// </summary>
/// <remarks>
/// Free of Avalonia types on purpose so the state can be tested without a UI host. The file and folder
/// properties are not named <c>Path</c> / <c>Directory</c> so that <see cref="System.IO.Path"/> stays
/// reachable unqualified in the view, which uses both side by side.
/// <see cref="LoadVersion"/> guards against overlapping loads: selecting conversations in quick
/// succession starts several async reads and only the newest one may write to <see cref="History"/>.
/// </remarks>
public class ConversationViewModel : ObservableObject
{
    /// <summary>Messages of the open conversation; the orchestrator appends its own turns here.</summary>
    public ObservableCollection<ChatMessage> History { get; } = [];

    /// <summary>Directory that stores the conversations of the current project.</summary>
    public string ConversationDirectory { get; set; } = "";

    /// <summary>File backing the open conversation.</summary>
    public string ConversationFilePath { get; set; } = "";

    /// <summary>Creation timestamp of the open conversation.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>User-visible title, or null while the conversation keeps its file name.</summary>
    public string? Title { get; set; }

    /// <summary>Increments on every conversation switch so stale async loads discard their result.</summary>
    public int LoadVersion { get; set; }

    /// <summary>Clears messages and identity so the conversation starts over at <paramref name="filePath"/>.</summary>
    public void Reset(string filePath)
    {
        LoadVersion++;
        ConversationFilePath = filePath;
        CreatedAt = DateTimeOffset.Now;
        Title = null;
        History.Clear();
    }
}
