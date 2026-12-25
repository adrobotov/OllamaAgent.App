using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    private async Task LoadModelsAsync()
    {
        try
        {
            var selected = SelectedModel ?? _configuredModel;
            var models = await _ollama.GetModelsAsync();
            Models.Clear();
            foreach (var model in models) Models.Add(model);
            SelectedModel = AgentSettings.SelectAvailableModel(models, selected);
            _ = LoadModelInfoAsync(SelectedModel);
            _ = LoadRunningModelsAsync();
            SetConnection(
                models.Count > 0
                    ? UiText.Format("Strings.ModelsLoaded", "● подключено · {0} моделей", models.Count)
                    : UiText.Get("Strings.ModelsEmpty", "● подключено · модели не найдены"),
                models.Count > 0 ? "ok" : "warning");
        }
        catch (Exception ex)
        {
            _logger.Warning($"Ollama models unavailable: {ex.Message}", "ui");
            SetConnection(UiText.Format("Strings.OllamaUnavailable", "● Ollama недоступен · {0}", OllamaEndpoint), "error");
        }
    }

    private void SetConnection(string text, string state)
    {
        ConnectionStatus = text;
        ConnectionState = state;
    }

    public bool ConnectionOk => ConnectionState == "ok";

    public bool ConnectionError => ConnectionState == "error";

    partial void OnConnectionStateChanged(string value)
    {
        OnPropertyChanged(nameof(ConnectionOk));
        OnPropertyChanged(nameof(ConnectionError));
    }

    [RelayCommand]
    private Task RefreshModelsAsync() => LoadModelsAsync();
}
