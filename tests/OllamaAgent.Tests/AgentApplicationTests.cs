using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class AgentApplicationTests
{
    [Fact]
    public void ApplicationEmbedsWindowIconAsset()
    {
        // Regression: MainWindow.axaml references avares://OllamaAgent.App/Assets/appicon.png.
        // Without an <AvaloniaResource Include="Assets\**" /> item the URI does not resolve and
        // the window fails to load at startup.
        var assembly = typeof(ProductInfo).Assembly;
        var resourceName = Array.Find(assembly.GetManifestResourceNames(), name => name.EndsWith("!AvaloniaResources", StringComparison.Ordinal));
        Assert.NotNull(resourceName);

        using var resource = assembly.GetManifestResourceStream(resourceName!);
        Assert.NotNull(resource);

        using var reader = new BinaryReader(resource!);
        var payload = System.Text.Encoding.UTF8.GetString(reader.ReadBytes((int)resource!.Length));

        // The manifest stores paths relative to the assembly, e.g. "/Assets/appicon.png".
        Assert.Contains("/Assets/appicon.png", payload, StringComparison.Ordinal);
    }
}
