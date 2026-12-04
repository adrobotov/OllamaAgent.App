using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>A toggle for one available tool in the tools list.</summary>
public sealed class ToolOptionViewModel : ObservableObject
{
    private bool _isChecked;

    public ToolOptionViewModel(string name, bool isChecked)
    {
        Name = name;
        DisplayName = name.Replace('_', ' ');
        _isChecked = isChecked;
    }

    /// <summary>Raw tool name, used to build the enabled-tools set.</summary>
    public string Name { get; }

    /// <summary>Name shown in the UI.</summary>
    public string DisplayName { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}
