using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Thin view over <see cref="SettingsViewModel"/>: the XAML binds to the view model, and this code-behind
/// only wires the field-level events that cannot be expressed as bindings (endpoint focus/enter refresh).
/// </summary>
/// <remarks>
/// The parameterless constructor exists so the XAML compiler can generate the <c>Build</c> method for the
/// compiled bindings; the view model is attached afterwards through <see cref="InitializeAsync"/>.
/// </remarks>
public sealed partial class SettingsWindow : Window
{
    private SettingsViewModel _viewModel = null!;

    public SettingsWindow() => InitializeComponent();

    /// <summary>Attaches the view model and wires the endpoint refresh events. Call before showing the window.</summary>
    public void InitializeAsync(AgentSettings settings, string path, IEnumerable<Project> projects, IEnumerable<string> toolNames, Func<string, Task<IReadOnlyList<string>>> loadModels)
    {
        _viewModel = new SettingsViewModel(settings, path, projects, toolNames, loadModels);
        DataContext = _viewModel;
        EndpointBox.LostFocus += async (_, _) => await _viewModel.RefreshModelsCommand.ExecuteAsync(null);
        EndpointBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await _viewModel.RefreshModelsCommand.ExecuteAsync(null); };
        _ = _viewModel.RefreshModelsCommand.ExecuteAsync(null);
        SaveButton.Click += async (_, _) => { await _viewModel.SaveCommand.ExecuteAsync(null); Close(true); };
    }

    private void CancelButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close(false);
}
