using Avalonia.Input;

namespace OllamaAgent.App;

public static class KeyboardShortcuts
{
    public static bool ShouldSendPrompt(Key key, KeyModifiers modifiers) =>
        key == Key.Enter && modifiers.HasFlag(KeyModifiers.Control);
}
