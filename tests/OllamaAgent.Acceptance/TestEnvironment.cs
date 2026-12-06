using System.Runtime.CompilerServices;

namespace OllamaAgent.Acceptance;

/// <summary>
/// Redirects <see cref="OllamaAgent.App.AppPaths"/> into a throwaway directory before any test runs.
/// The acceptance suite drives the production view model, which reads and writes settings, session and
/// projects through AppPaths; without this root the suite would mutate the developer's real application data.
/// </summary>
internal static class TestEnvironment
{
    private static readonly string Root = Path.Combine(
        Path.GetTempPath(), "OllamaAgent.Acceptance." + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void RedirectAppData()
    {
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable("OLLAMA_AGENT_APPDATA", Root);
    }
}
