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

    [Fact]
    public void ApplicationIconFileIsAWellFormedIco()
    {
        // Regression: the .ico used as <ApplicationIcon> once declared dwBytesInRes = 0 while still
        // carrying 3.6 KB of PNG data. Windows and Avalonia then failed to decode it and any window
        // without an explicit Icon crashed on ShowDialog with "Unable to load bitmap from provided data".
        var path = FindRepositoryFile("src/OllamaAgent.App/Assets/appicon.ico");
        Assert.NotNull(path);

        var bytes = File.ReadAllBytes(path!);
        Assert.True(bytes.Length > 22, "The icon must contain a header and image data.");

        // ICONDIR: reserved (0), type (1 = icon), image count.
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 4));

        // ICONDIRENTRY: dwBytesInRes must describe exactly the data that follows the 22-byte header.
        var bytesInResource = BitConverter.ToUInt32(bytes, 14);
        var imageOffset = BitConverter.ToUInt32(bytes, 18);
        Assert.Equal(22u, imageOffset);
        Assert.Equal((uint)(bytes.Length - imageOffset), bytesInResource);

        // The 256x256 entry stores a PNG, so the payload must start with the PNG signature.
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(bytes.AsSpan((int)imageOffset, signature.Length).SequenceEqual(signature), "The icon payload is not a PNG.");
    }

    private static string? FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
