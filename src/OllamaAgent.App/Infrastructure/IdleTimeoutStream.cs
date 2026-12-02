namespace OllamaAgent.App.Infrastructure;

/// <summary>
/// Wraps a stream so that a read which makes no progress within <paramref name="idleTimeout"/> fails
/// with <see cref="TimeoutException"/> instead of waiting forever.
/// </summary>
/// <remarks>
/// <see cref="System.Net.Http.SocketsHttpHandler"/> exposes <c>ConnectTimeout</c> but has no read timeout
/// property, and <see cref="System.Net.Http.HttpClient.Timeout"/> bounds the whole request, which is
/// unusable for token streaming. Enforcing the limit per read keeps a stalled connection from pinning the
/// caller for the full request timeout while still allowing a slow but progressing stream to run for as
/// long as it keeps producing data.
/// </remarks>
public sealed class IdleTimeoutStream(Stream inner, TimeSpan idleTimeout) : Stream
{
    private readonly Stream inner = inner;
    private readonly TimeSpan idleTimeout = idleTimeout;

    /// <summary>Whether a non-positive or infinite timeout disables the guard, leaving reads unbounded.</summary>
    public bool IsTimeoutEnabled => idleTimeout > TimeSpan.Zero && idleTimeout != Timeout.InfiniteTimeSpan;

    /// <summary>Returns <paramref name="stream"/> untouched when <paramref name="idleTimeout"/> disables the guard.</summary>
    public static Stream Wrap(Stream stream, TimeSpan idleTimeout)
        => idleTimeout > TimeSpan.Zero && idleTimeout != Timeout.InfiniteTimeSpan ? new IdleTimeoutStream(stream, idleTimeout) : stream;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }

    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => inner.Read(buffer);
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => inner.SetLength(value);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!IsTimeoutEnabled) return await inner.ReadAsync(buffer, cancellationToken);

        var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idleCts.CancelAfter(idleTimeout);
        try
        {
            var read = await inner.ReadAsync(buffer, idleCts.Token);
            idleCts.Dispose();
            return read;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The abandoned inner read may still be unregistering its callback, so the source is left
            // alive on this path. Timeouts are exceptional, making the single leaked source per failure
            // preferable to a race against a disposed token source.
            throw new TimeoutException($"No data received for {(int)idleTimeout.TotalSeconds} s.");
        }
        catch
        {
            idleCts.Dispose();
            throw;
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }

    // Base Stream.DisposeAsync ends up calling Dispose(false), which would skip the wrapped stream.
    public override ValueTask DisposeAsync() => inner.DisposeAsync();
}
