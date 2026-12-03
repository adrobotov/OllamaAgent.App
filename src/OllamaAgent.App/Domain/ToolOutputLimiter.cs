namespace OllamaAgent.App;

/// <summary>
/// Bounds tool output to <see cref="ToolPolicy.MaxOutputLength"/> so a chatty command cannot blow the
/// context window, whether the bytes arrive as a finished string or as a stream still being produced.
/// </summary>
/// <remarks>
/// The cap is read once: <see cref="ToolPolicy"/> is a record with init-only members, so the limit cannot
/// change while a tool instance is alive. Both paths append the same truncation marker, which is what the
/// model is told to look for.
/// </remarks>
internal sealed class ToolOutputLimiter(int maxLength)
{
    private readonly int _maximum = Math.Clamp(maxLength, 1, 1_000_000);

    private string Truncated => Environment.NewLine + "[output truncated]";

    public string Limit(string output)
        => output.Length <= _maximum ? output : output[.._maximum] + Truncated;

    /// <summary>
    /// Reads the stream up to the cap and keeps draining it afterwards, so the producer is never left
    /// blocked on a full pipe while the reader stops early.
    /// </summary>
    public async Task<string> ReadLimitedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[Math.Min(_maximum, 4096)];
        var output = new char[_maximum];
        var length = 0;
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;
            if (length < _maximum)
            {
                var copied = Math.Min(read, _maximum - length);
                buffer.AsSpan(0, copied).CopyTo(output.AsSpan(length));
                length += copied;
                truncated = copied < read;
            }
            else truncated = true;
        }

        return new string(output, 0, length) + (truncated ? Truncated : "");
    }
}
