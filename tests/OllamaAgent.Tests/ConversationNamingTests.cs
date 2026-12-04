using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ConversationNamingTests
{
    [Theory]
    [InlineData("Release plan", "Release plan")]
    [InlineData("  spaced  ", "spaced")]
    [InlineData("a    b", "a b")]
    [InlineData("under_score-ok", "under_score-ok")]
    [InlineData("my/file:name", "myfilename")]
    [InlineData("../escape", "escape")]
    [InlineData("..\\escape", "escape")]
    [InlineData("tab\tseparated", "tab separated")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void ConversationNaming_KeepsOnlySafeCharacters(string? input, string expected)
        => Assert.Equal(expected, ConversationNaming.Sanitize(input));

    [Fact]
    public void ConversationNaming_TruncatesToTheConfiguredLimit()
    {
        var result = ConversationNaming.Sanitize(new string('a', Constants.MaxConversationNameLength + 40));

        Assert.Equal(Constants.MaxConversationNameLength, result.Length);
    }

    [Fact]
    public void ConversationNaming_DoesNotLeaveATrailingSpaceWhenTruncating()
    {
        var name = new string('a', Constants.MaxConversationNameLength - 1) + " tail";

        var result = ConversationNaming.Sanitize(name);

        Assert.DoesNotContain(' ', result[^1..]);
        Assert.Equal(Constants.MaxConversationNameLength - 1, result.Length);
    }
}
