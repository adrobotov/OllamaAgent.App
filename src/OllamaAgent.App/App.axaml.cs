using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LiveMarkdown.Avalonia;

namespace OllamaAgent.App;

public partial class App : Application
{
    public override void Initialize()
    {
        LiveMarkdown.Avalonia.MarkdownRenderer.ConfigurePipeline += pipeline => pipeline.UseExtendedMathematics();
        LiveMarkdown.Avalonia.MarkdownNode.Register<LiveMarkdown.Avalonia.MathInlineNode>();
        LiveMarkdown.Avalonia.MarkdownNode.Register<LiveMarkdown.Avalonia.MathBlockNode>();
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
