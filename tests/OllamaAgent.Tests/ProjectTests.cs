using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ProjectTests
{
    [Fact]
    public void Project_RequiresExistingDirectoryAndNormalizesPath()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var project = Project.Create("Test", Path.Combine(root.FullName, "."));
            Assert.Equal(root.FullName.TrimEnd(Path.DirectorySeparatorChar), project.RootPath);
            Assert.Throws<DirectoryNotFoundException>(() => Project.Create("Missing", Path.Combine(root.FullName, "missing")));
        }
        finally { root.Delete(true); }
    }
}
