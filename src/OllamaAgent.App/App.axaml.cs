using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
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
        MergeLanguageResources();
    }

    /// <summary>
    /// Merges the language file that matches the current UI culture. Russian is the fallback: the agent
    /// answers in Russian, so a culture without a file of its own is closer to Russian than to English.
    /// </summary>
    private void MergeLanguageResources()
    {
        if (Resources is not ResourceDictionary root)
            return;

        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ru";
        root.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://OllamaAgent.App/"))
        {
            Source = new Uri($"avares://OllamaAgent.App/UI/Resources/Strings.{language}.axaml")
        });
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
