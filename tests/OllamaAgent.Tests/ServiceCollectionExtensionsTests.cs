using Microsoft.Extensions.DependencyInjection;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddAgentServices_RegistersSingletonServices()
    {
        using var provider = new ServiceCollection().AddAgentServices(new StubUiInteraction()).BuildServiceProvider();

        var logger = provider.GetRequiredService<IAppLogger>();
        var httpProvider = provider.GetRequiredService<IHttpClientProvider>();
        var factory = provider.GetRequiredService<IAgentRuntimeFactory>();
        var updateChecker = provider.GetRequiredService<IUpdateChecker>();
        var viewModel = provider.GetRequiredService<MainViewModel>();

        Assert.Same(logger, provider.GetRequiredService<IAppLogger>());
        Assert.Same(httpProvider, provider.GetRequiredService<IHttpClientProvider>());
        Assert.Same(factory, provider.GetRequiredService<IAgentRuntimeFactory>());
        Assert.Same(updateChecker, provider.GetRequiredService<IUpdateChecker>());
        Assert.Same(viewModel, provider.GetRequiredService<MainViewModel>());
    }

    [Fact]
    public void AddAgentServices_BuildsViewModelOnTheRegisteredDependencies()
    {
        var ui = new StubUiInteraction();
        using var provider = new ServiceCollection().AddAgentServices(ui).BuildServiceProvider();

        var viewModel = provider.GetRequiredService<MainViewModel>();

        Assert.NotNull(viewModel);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.ProductVersion));
        Assert.StartsWith("Версия ", viewModel.ProductVersion);
    }

    [Fact]
    public void AddAgentServices_ResolvedFactoryCreatesRuntimeForProject()
    {
        var root = Path.Combine(Path.GetTempPath(), $"ollama-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            using var provider = new ServiceCollection().AddAgentServices(new StubUiInteraction()).BuildServiceProvider();
            var project = Project.Create("Demo", root);
            using var runtime = provider.GetRequiredService<IAgentRuntimeFactory>()
                .Create(new AgentSettings(), project, new RecordingApproval(true), new RecordingPlanApproval(true));

            Assert.NotNull(runtime.Ollama);
            Assert.NotNull(runtime.Tools);
            Assert.NotNull(runtime.Agent);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
