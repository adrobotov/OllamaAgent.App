using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    [ObservableProperty] private bool _hasUpdate;
    [ObservableProperty] private string _updateText = "";

    private Uri? _updateUri;

    /// <summary>
    /// Asks the release feed whether a newer build exists. The answer is never waited for: the check is a
    /// nicety, and a slow or unreachable feed must not delay the window from becoming usable.
    /// </summary>
    private async Task CheckForUpdateAsync()
    {
        if (!Version.TryParse(ProductInfo.Version, out var current))
            return;

        var info = await _updateChecker.CheckAsync(current);
        if (info is null)
            return;

        _updateUri = info.DownloadUri;
        UpdateText = UiText.Format("Strings.UpdateAvailable", "Доступна версия {0} — установлена {1}", info.Version, ProductInfo.Version);
        HasUpdate = true;
    }

    /// <summary>Opens the download page of the release that was found.</summary>
    [RelayCommand]
    private Task OpenUpdateAsync() => _updateUri is { } uri ? _ui.OpenUriAsync(uri) : Task.CompletedTask;
}
