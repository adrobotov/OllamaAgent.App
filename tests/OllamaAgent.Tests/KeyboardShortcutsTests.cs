using OllamaAgent.App;
using Avalonia.Input;

namespace OllamaAgent.Tests;

public sealed class KeyboardShortcutsTests
{
    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, true)]
    [InlineData(Key.Enter, KeyModifiers.None, false)]
    [InlineData(Key.Space, KeyModifiers.Control, false)]
    public void KeyboardShortcuts_RecognizesCtrlEnter(Key key, KeyModifiers modifiers, bool expected)
    {
        Assert.Equal(expected, KeyboardShortcuts.ShouldSendPrompt(key, modifiers));
    }
}
