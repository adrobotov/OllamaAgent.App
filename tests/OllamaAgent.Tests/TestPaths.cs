using System.Runtime.CompilerServices;

namespace OllamaAgent.Tests;

/// <summary>
/// Points <see cref="OllamaAgent.App.AppPaths"/> at a throwaway directory for the whole assembly.
/// Production code creates per-project files under the application directory (workflow journal, docs index),
/// so a unit test that builds a real runtime would otherwise write into the developer's own application data.
/// </summary>
internal static class TestPaths
{
    [ModuleInitializer]
    internal static void RedirectAppData()
    {
        var root = Path.Combine(Path.GetTempPath(), "OllamaAgent.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("OLLAMA_AGENT_APPDATA", root);
    }
}
