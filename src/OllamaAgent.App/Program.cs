using Avalonia;
using System;

namespace OllamaAgent.App;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        InstallCrashReporter();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Last resort logging. An exception thrown on a background thread, or a faulted task nobody awaits,
    // would otherwise end the process without leaving a trace in the log.
    private static void InstallCrashReporter()
    {
        var logger = new FileAppLogger(AppPaths.LogPath);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            logger.Error("Unhandled exception", e.ExceptionObject as Exception, "crash");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            logger.Error("Unobserved task exception", e.Exception, "crash");
            e.SetObserved();
        };
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
