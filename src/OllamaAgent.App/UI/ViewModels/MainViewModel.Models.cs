using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OllamaAgent.App.UI;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Models Ollama currently holds in memory, as reported by <c>/api/ps</c>.</summary>
    public ObservableCollection<RunningModelViewModel> RunningModels { get; } = [];

    [ObservableProperty] private string _modelInfoText = "";
    [ObservableProperty] private string _runningModelsStatus = "";

    private ModelDetails? _modelDetails;

    public bool HasRunningModels => RunningModels.Count > 0;

    /// <summary>Context window shown in the usage indicator: the configured <c>num_ctx</c>, else the model's.</summary>
    internal int ContextWindow => _settings.CreateGenerationOptions().NumContext ?? _modelDetails?.ContextLength ?? 0;

    partial void OnSelectedModelChanged(string? value) => _ = LoadModelInfoAsync(value);

    [RelayCommand]
    private Task RefreshModelInfoAsync() => LoadModelInfoAsync(SelectedModel);

    [RelayCommand]
    private Task RefreshRunningModelsAsync() => LoadRunningModelsAsync();

    /// <summary>Releases one loaded model from Ollama memory and refreshes the list.</summary>
    [RelayCommand]
    private async Task UnloadModelAsync(RunningModelViewModel? running)
    {
        if (running is null) return;
        try
        {
            await _ollama.UnloadModelAsync(running.Name);
            await LoadRunningModelsAsync();
        }
        catch (Exception ex) when (IsModelProbeFailure(ex))
        {
            _logger.Warning($"Unloading model {running.Name} failed: {ex.Message}", "ui");
            RunningModelsStatus = UiText.Format("Strings.UnloadModelFailed", "Не удалось выгрузить модель {0}: {1}", running.Name, ex.Message);
        }
    }

    internal async Task LoadModelInfoAsync(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            _modelDetails = null;
            ModelInfoText = "";
            return;
        }

        try
        {
            var details = await _ollama.GetModelInfoAsync(model);
            _modelDetails = details;
            ModelInfoText = FormatModelInfo(details);
        }
        catch (Exception ex) when (IsModelProbeFailure(ex))
        {
            _logger.Warning($"Model info unavailable for {model}: {ex.Message}", "ui");
            _modelDetails = null;
            ModelInfoText = UiText.Format("Strings.ModelInfoFailed", "Информация о модели недоступна: {0}", ex.Message);
        }
    }

    internal async Task LoadRunningModelsAsync()
    {
        try
        {
            var running = await _ollama.GetRunningModelsAsync();
            RunningModels.Clear();
            foreach (var model in running) RunningModels.Add(new RunningModelViewModel(model));
            RunningModelsStatus = running.Count == 0
                ? UiText.Get("Strings.RunningModelsEmpty", "Загруженных моделей нет")
                : UiText.Format("Strings.RunningModelsCount", "Загружено моделей: {0}", running.Count);
        }
        catch (Exception ex) when (IsModelProbeFailure(ex))
        {
            _logger.Warning($"Running models unavailable: {ex.Message}", "ui");
            RunningModelsStatus = UiText.Get("Strings.RunningModelsFailed", "Не удалось получить список загруженных моделей");
        }

        OnPropertyChanged(nameof(HasRunningModels));
    }

    internal static string FormatModelInfo(ModelDetails info)
    {
        var parts = new List<string>();
        if (info.ContextLength is { } context)
            parts.Add(UiText.Format("Strings.ModelInfoContext", "контекст {0}", context));
        if (!string.IsNullOrWhiteSpace(info.Quantization))
            parts.Add(UiText.Format("Strings.ModelInfoQuantization", "квантование {0}", info.Quantization));
        if (!string.IsNullOrWhiteSpace(info.ParameterSize))
            parts.Add(UiText.Format("Strings.ModelInfoParameters", "параметры {0}", info.ParameterSize));
        if (info.Capabilities.Count > 0)
            parts.Add(UiText.Format("Strings.ModelInfoCapabilities", "возможности: {0}", string.Join(", ", info.Capabilities)));
        return parts.Count == 0 ? UiText.Get("Strings.ModelInfoUnknown", "Нет информации о модели") : string.Join(" · ", parts);
    }

    private static bool IsModelProbeFailure(Exception ex)
        => ex is HttpRequestException or InvalidDataException or TaskCanceledException or OperationCanceledException or IOException or System.Text.Json.JsonException;
}
