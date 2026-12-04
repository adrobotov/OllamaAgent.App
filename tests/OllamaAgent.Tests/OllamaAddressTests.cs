using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class OllamaAddressTests
{
    [Theory]
    [InlineData("http://localhost:11434", "http://localhost:11434/")]
    [InlineData("http://localhost:11434/", "http://localhost:11434/")]
    [InlineData("  https://ollama.example  ", "https://ollama.example/")]
    [InlineData("http://192.168.1.20:11434/v1", "http://192.168.1.20:11434/v1/")]
    public void OllamaAddress_TryNormalize_ProducesABaseAddressWithTrailingSlash(string value, string expected)
    {
        Assert.True(OllamaAddress.TryNormalize(value, out var normalized, out var error));

        Assert.Null(error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-url")]
    [InlineData("file:///tmp/ollama")]
    [InlineData("localhost:11434")]
    [InlineData("https://ollama.example?token=secret")]
    [InlineData("https://ollama.example/#anchor")]
    public void OllamaAddress_TryNormalize_RejectsUnusableValuesWithAReason(string? value)
    {
        Assert.False(OllamaAddress.TryNormalize(value, out var normalized, out var error));

        Assert.Equal(OllamaAddress.Default, normalized);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void OllamaAddress_TryNormalize_KeepsSchemeAndPortOfARemoteServer()
    {
        Assert.True(OllamaAddress.TryNormalize("https://gpu.local:11434", out var normalized, out _));

        Assert.Equal("https://gpu.local:11434/", normalized);
    }

    [Theory]
    [InlineData("http://localhost:11434/", "localhost:11434")]
    [InlineData("https://gpu.local:11434/", "gpu.local:11434")]
    [InlineData("https://ollama.example/", "ollama.example")]
    [InlineData("http://ollama.example:8080/", "ollama.example:8080")]
    [InlineData("not-an-url", "not-an-url")]
    public void OllamaAddress_DisplayName_ShortensTheEndpointToHostAndPort(string? endpoint, string expected)
    {
        Assert.Equal(expected, OllamaAddress.DisplayName(endpoint));
    }
}
