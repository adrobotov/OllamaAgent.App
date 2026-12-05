using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>
/// State of the single-line prompt dialog shown by <see cref="DialogWindows.PromptAsync"/>.
/// </summary>
public sealed partial class PromptViewModel : ObservableObject
{
    [ObservableProperty] private string _text = "";

    /// <summary>Result signalled when the dialog closes: the entered text or null when cancelled.</summary>
    public string? Result { get; private set; }

    public void Accept() => Result = Text;

    public void Cancel() => Result = null;
}
