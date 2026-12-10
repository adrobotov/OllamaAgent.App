using OllamaAgent.App;

namespace OllamaAgent.Tests;

// Pins the numeric bounds that the agent, the tools and the settings window share. The values are
// not interesting on their own: the ordering between min/default/max is what keeps a clamp from
// inverting, so a change that breaks the ordering has to be a deliberate edit of this test.
public sealed class ConstantsTests
{
    [Fact]
    public void ConstantsDocumentTheirBounds()
    {
        Assert.Equal(8, Constants.MaxToolCallTurns);

        Assert.True(Constants.MinCommandTimeoutSeconds < Constants.DefaultCommandTimeoutSeconds);
        Assert.True(Constants.DefaultCommandTimeoutSeconds < Constants.MaxCommandTimeoutSeconds);

        Assert.True(Constants.MinMaxOutputLength < Constants.DefaultMaxOutputLength);
        Assert.True(Constants.DefaultMaxOutputLength < Constants.MaxMaxOutputLength);

        Assert.True(Constants.MinimumHistoryMessages < Constants.DefaultMaxHistoryMessages);
        Assert.True(Constants.DefaultMaxHistoryMessages < Constants.MaxHistoryMessagesForPolicy);
    }
}
