using OllamaAgent.App;

namespace OllamaAgent.Tests;

public sealed class ProjectStoreTests
{
    [Fact]
    public async Task ProjectStore_RejectsDuplicateRootPaths()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var first = Project.Create("One", root.FullName);
            var second = Project.Create("Two", root.FullName);
            await Assert.ThrowsAsync<InvalidOperationException>(() => ProjectStore.SaveAsync(path, [first, second]));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_CreatesOneDefaultProjectForRoot()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var first = await ProjectStore.GetOrCreateDefaultAsync(path, root.FullName);
            var second = await ProjectStore.GetOrCreateDefaultAsync(path, root.FullName + Path.DirectorySeparatorChar);
            Assert.Equal(first.Id, second.Id);
            Assert.Single(await ProjectStore.LoadAsync(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_RecoversFromCorruptFile()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            await File.WriteAllTextAsync(path, "not-json");

            var projects = await ProjectStore.LoadAsync(path);

            Assert.Empty(projects);
            Assert.False(File.Exists(path));
            Assert.NotEmpty(Directory.GetFiles(root.FullName, "projects.json.corrupt-*"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_FallsBackToCurrentDirectoryWhenRootMissing()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        var missing = Path.Combine(root.FullName, "does-not-exist");
        try
        {
            var project = await ProjectStore.GetOrCreateDefaultAsync(path, missing);

            Assert.True(Directory.Exists(project.RootPath));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProjectStore_DefaultProjectCompletesUnderSingleThreadContext()
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "projects.json");
        try
        {
            var task = Task.Run(() => ProjectStore.GetOrCreateDefaultAsync(path, root.FullName));
            Assert.True(await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(2))) == task);
            Assert.Equal(root.FullName.TrimEnd(Path.DirectorySeparatorChar), (await task).RootPath);
        }
        finally { root.Delete(true); }
    }
}
