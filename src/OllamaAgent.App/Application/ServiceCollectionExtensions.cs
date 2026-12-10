using Microsoft.Extensions.DependencyInjection;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.App;

/// <summary>
/// Composition root: registers the application services in a <see cref="IServiceCollection"/>.
/// The domain layer stays free of DI references; only the composition root and the view model
/// factory know about the container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the core services: logging, HTTP transport, runtime factory and the main view model.
    /// <paramref name="uiInteraction"/> is supplied by the caller (the window) because it needs
    /// an Avalonia <c>Window</c> reference that is not available at registration time.
    /// </summary>
    public static IServiceCollection AddAgentServices(this IServiceCollection services, IUiInteraction uiInteraction)
    {
        services.AddSingleton<IAppLogger>(_ => new FileAppLogger(AppPaths.LogPath));
        services.AddSingleton<IHttpClientProvider, HttpClientProvider>();
        services.AddSingleton<IUpdateChecker>(sp => new UpdateChecker(
            sp.GetRequiredService<IHttpClientProvider>(),
            logger: sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<IAgentRuntimeFactory>(sp =>
            new AgentRuntimeFactory(
                sp.GetRequiredService<IHttpClientProvider>(),
                sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton(sp => new MainViewModel(
            sp.GetRequiredService<IAppLogger>(),
            sp.GetRequiredService<IAgentRuntimeFactory>(),
            uiInteraction,
            sp.GetRequiredService<IHttpClientProvider>()));
        return services;
    }
}
