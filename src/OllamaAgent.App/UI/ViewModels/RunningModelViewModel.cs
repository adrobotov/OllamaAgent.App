using System.Globalization;
using OllamaAgent.App.UI;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>Display wrapper for a model currently loaded in Ollama memory.</summary>
public sealed class RunningModelViewModel(RunningModel model)
{
    public RunningModel Model { get; } = model;

    public string Name => Model.Name;

    public string Summary
    {
        get
        {
            var parts = new List<string> { FormatSize(Model.SizeBytes) };
            if (Model.SizeVramBytes > 0)
                parts.Add(UiText.Format("Strings.RunningModelVram", "VRAM {0}", FormatSize(Model.SizeVramBytes)));
            if (Model.ExpiresAt is { } expires)
                parts.Add(UiText.Format("Strings.RunningModelUntil", "до {0:HH:mm}", expires.ToLocalTime()));
            return string.Join(" · ", parts);
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", value, units[index]);
    }
}
