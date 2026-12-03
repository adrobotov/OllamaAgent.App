using OllamaAgent.App;
using System.Text;

namespace OllamaAgent.Tests;

public sealed class OllamaStreamingParserTests
{
    [Fact]
    public async Task OllamaStreamingParser_ParsesContentAndToolCalls()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"hello\"}}\n" +
            "{\"message\":{\"tool_calls\":[{\"id\":\"call-1\",\"function\":{\"name\":\"filesystem\",\"arguments\":{\"argument\":\".\"}}}]}}\n" +
            "{\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("hello", turn.Content);
        Assert.Single(turn.ToolCalls);
        Assert.Equal("filesystem", turn.ToolCalls[0].Name);
    }

    [Fact]
    public async Task OllamaStreamingParser_ReportsDeltasAndMetrics()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"part 1 \"},\"done\":false}\n" +
            "{\"message\":{\"content\":\"part 2\"},\"done\":false}\n" +
            "{\"done\":true,\"prompt_eval_count\":10,\"eval_count\":20,\"eval_duration\":1000000000}\n"));
        var deltas = new List<string>();

        var turn = await OllamaStreamingParser.ParseAsync(stream, deltas.Add);

        Assert.Equal(["part 1 ", "part 2"], deltas);
        Assert.Equal("part 1 part 2", turn.Content);
        Assert.Equal(10, turn.PromptEvalCount);
        Assert.Equal(20, turn.EvalCount);
        Assert.Equal(TimeSpan.FromSeconds(1), turn.EvalDuration);
    }

    [Fact]
    public async Task OllamaStreamingParser_ParsesMultipleJsonObjectsOnSameLine()
    {
        // Ollama may send multiple JSON objects on the same line separated by newlines
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"hello\"},\"done\":false}{\"message\":{\"content\":\" world\"},\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("hello world", turn.Content);
        Assert.Empty(turn.ToolCalls);
    }

    [Fact]
    public async Task OllamaStreamingParser_ParsesPartialJsonFragments()
    {
        // Simulates Ollama sending a JSON object split across two lines
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"partial\"}}\n{\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("partial", turn.Content);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsOnIncompleteStream()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"incomplete\"}}"));

        await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));
    }

    [Fact]
    public async Task OllamaStreamingParser_ExtractsMetricsFromDoneChunk()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"answer\"},\"done\":false}\n" +
            "{\"done\":true,\"prompt_eval_count\":10,\"eval_count\":20,\"eval_duration\":500000000}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("answer", turn.Content);
        Assert.Equal(10, turn.PromptEvalCount);
        Assert.Equal(20, turn.EvalCount);
        Assert.NotNull(turn.EvalDuration);
        Assert.True(turn.EvalDuration.Value.TotalMilliseconds > 0);
    }

    [Fact]
    public async Task OllamaStreamingParser_AcceptsStreamsLongerThanLegacyTokenLimit()
    {
        // Regression: the parser aborted after 1024 chunks, so every answer longer than roughly
        // 1024 tokens failed. Ollama sends one chunk per token, so long answers must be accepted.
        const int chunks = 5000;
        var payload = string.Concat(Enumerable.Repeat("{\"message\":{\"content\":\"a\"},\"done\":false}\n", chunks))
            + "{\"done\":true}\n";
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(payload));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal(chunks, turn.Content.Length);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsWhenPendingBufferExceedsLimit()
    {
        var payload = "{\"message\":{\"content\":\"" + new string('x', Constants.MaxPendingBufferCharacters + 1024);
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(payload));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));

        Assert.Contains("buffer exceeded", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OllamaStreamingParser_SkipsStrayClosingBraceBeforeValidChunk()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "}\n{\"message\":{\"content\":\"ok\"},\"done\":true}\n"));

        var turn = await OllamaStreamingParser.ParseAsync(stream);

        Assert.Equal("ok", turn.Content);
    }

    [Fact]
    public async Task OllamaStreamingParser_ThrowsWhenStreamEndsInsideJsonObject()
    {
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"message\":{\"content\":\"cut off"));

        await Assert.ThrowsAsync<InvalidDataException>(() => OllamaStreamingParser.ParseAsync(stream));
    }
}
