using Markdig;

namespace OllamaAgent.App;

public static class MarkdownRenderer
{
    private static readonly System.Text.RegularExpressions.Regex FencedCode = new(
        "```[^\\r\\n]*\\r?\\n(?<code>.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions().UsePipeTables().UseMathematics().Build();

    public static string ToHtml(string markdown) => Markdig.Markdown.ToHtml(markdown, Pipeline);

    public static IReadOnlyList<string> ExtractCodeBlocks(string markdown)
        => FencedCode.Matches(markdown).Select(match => match.Groups["code"].Value.TrimEnd('\r', '\n')).ToArray();
}
