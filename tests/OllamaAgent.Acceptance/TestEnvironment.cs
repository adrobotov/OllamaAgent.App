using System.Runtime.CompilerServices;

namespace OllamaAgent.Acceptance;

/// <summary>
/// Redirects <see cref="OllamaAgent.App.AppPaths"/> into throwaway directories before tests run.
/// The acceptance suite drives the production view model, which reads and writes settings, session and
/// projects through AppPaths; without this isolation each test would see the previous test's session.
/// </summary>
internal static class TestEnvironment
{
    private const string AppDataOverrideVariable = "OLLAMA_AGENT_APPDATA";
    private static readonly string Root = Path.Combine(
        Path.GetTempPath(), "OllamaAgent.Acceptance." + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void RedirectAppData()
    {
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable(AppDataOverrideVariable, Root);
    }

    /// <summary>
    /// Creates a fresh application data root for one test. xUnit runs test classes in parallel by default,
    /// so each test must not depend on a shared session/project file.
    /// </summary>
    public static string UseIsolatedAppData()
    {
        var root = Path.Combine(Path.GetTempPath(), "OllamaAgent.Acceptance." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable(AppDataOverrideVariable, root);
        return root;
    }
}
