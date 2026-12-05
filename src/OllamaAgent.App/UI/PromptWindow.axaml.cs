using Avalonia.Controls;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view over <see cref="PromptViewModel"/>: the XAML binds to the view model, and this code-behind
/// only wires the OK button and the closed event.
/// </summary>
/// <remarks>
/// The parameterless constructor exists so the XAML compiler can generate the <c>Build</c> method for the
/// compiled bindings; the title and initial text are supplied through <see cref="Initialize"/>.
/// </remarks>
public sealed partial class PromptWindow : Window
{
    private readonly PromptViewModel _viewModel = new();

    public PromptWindow() => InitializeComponent();

    /// <summary>Sets the title and the initial text. Call before showing the window.</summary>
    public void Initialize(string title, string initial)
    {
        Title = title;
        _viewModel.Text = initial;
        DataContext = _viewModel;
        OkButton.Click += (_, _) => { _viewModel.Accept(); Close(); };
        Closed += (_, _) => { _viewModel.Cancel(); };
    }

    /// <summary>The entered text, or null when the dialog was cancelled.</summary>
    public string? Result => _viewModel.Result;
}
