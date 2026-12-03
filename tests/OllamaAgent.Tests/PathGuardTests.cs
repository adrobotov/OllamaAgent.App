using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class PathGuardTests
{
    [Fact]
    public void PathGuard_ComparisonMatchesPlatformSemantics()
    {
        var allowed = Path.Combine(Path.GetTempPath(), "ollama-agent-case") + Path.DirectorySeparatorChar;
        var otherCase = Path.Combine(Path.GetTempPath(), "OLLAMA-AGENT-CASE", "file.txt");

        Assert.Equal(OperatingSystem.IsWindows(), PathGuard.IsWithinFullPath(otherCase, allowed));
    }
}
