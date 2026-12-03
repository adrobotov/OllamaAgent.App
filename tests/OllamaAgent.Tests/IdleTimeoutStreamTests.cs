using OllamaAgent.App.Infrastructure;
using System.Text;
using OllamaAgent.App;
using System.Diagnostics;

namespace OllamaAgent.Tests;

/// <summary>
/// <see cref="IdleTimeoutStream"/> only guards asynchronous reads, so every other member has to stay a
/// plain delegation. A wrapper that answers a passthrough call with the <see cref="Stream"/> base-class
/// default would surface as <see cref="NotSupportedException"/> from inside HttpClient, far from the
/// code that caused it, so the forwarding is asserted explicitly.
/// </summary>
public sealed class IdleTimeoutStreamTests
{
    [Fact]
    public void CapabilitiesComeFromTheWrappedStream()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));

        Assert.True(guarded.CanRead);
        Assert.True(guarded.CanSeek);
        Assert.True(guarded.CanWrite);
        Assert.Equal(3, guarded.Length);
    }

    [Fact]
    public void ASeekableInnerStreamKeepsPositionAndLengthControllable()
    {
        using var source = new MemoryStream();
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));

        guarded.Position = 5;
        Assert.Equal(5, guarded.Position);
        Assert.Equal(2, guarded.Seek(2, SeekOrigin.Begin));
        Assert.Equal(4, guarded.Seek(2, SeekOrigin.Current));

        guarded.Write(new byte[] { 1, 2, 3, 4 }, 0, 4);
        guarded.SetLength(2);
        Assert.Equal(2, guarded.Length);
    }

    [Fact]
    public void SynchronousReadsAndWritesForwardToTheInnerStream()
    {
        using var source = new MemoryStream();
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));

        guarded.Write(new byte[] { 9, 8, 7 }, 0, 2);
        guarded.Write(new ReadOnlySpan<byte>([6, 5]));
        guarded.Flush();
        Assert.Equal(4, guarded.Length);

        guarded.Seek(0, SeekOrigin.Begin);
        var buffer = new byte[4];
        Assert.Equal(3, guarded.Read(buffer, 0, 3));
        Assert.Equal(new byte[] { 9, 8, 6 }, buffer[..3]);
        Assert.Equal(1, guarded.Read(buffer.AsSpan(0, 1)));
        Assert.Equal((byte)5, buffer[0]);
    }

    [Fact]
    public async Task AsynchronousWritesForwardWithoutBeingTimeBounded()
    {
        // The guard exists for reads only: a stalled write is the caller's backpressure, not a stuck
        // server, so it must not be turned into a TimeoutException.
        using var source = new MemoryStream();
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromMilliseconds(1));

        await guarded.WriteAsync(new byte[] { 1, 2 }, 0, 2);
        await guarded.WriteAsync(new byte[] { 3, 4 }.AsMemory());
        await guarded.FlushAsync();

        Assert.Equal(4, guarded.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, source.ToArray());
    }

    [Fact]
    public async Task ByteArrayReadOverloadSharesTheGuardedMemoryPath()
    {
        // The legacy overload is what HttpClient uses when it hands out an ArrayPool-backed byte[], and
        // it has to reach the same timeout logic rather than the unguarded Stream base implementation.
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("timeout"));
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));
        var buffer = new byte[7];

        Assert.Equal(7, await guarded.ReadAsync(buffer, 0, 7, CancellationToken.None));
        Assert.Equal("timeout", Encoding.UTF8.GetString(buffer));
        Assert.Equal(0, await guarded.ReadAsync(buffer, 0, 7, CancellationToken.None));
    }

    [Fact]
    public async Task ByteArrayReadOverloadTimesOutLikeTheMemoryOne()
    {
        using var stalled = new StallStream();
        using var guarded = new IdleTimeoutStream(stalled, TimeSpan.FromMilliseconds(50));
        var buffer = new byte[16];

        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            var read = await guarded.ReadAsync(buffer, 0, 16, CancellationToken.None);
            Assert.Equal(0, read);
        });
    }

    [Fact]
    public async Task DisposingTheWrapperDisposesTheInnerStream()
    {
        var source = new TrackingStream();
        var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));

        await guarded.DisposeAsync();
        Assert.True(source.DisposeAsyncCalled);

        using var second = new TrackingStream();
        using (new IdleTimeoutStream(second, TimeSpan.FromSeconds(30))) { }
        Assert.True(second.DisposeCalled);
    }

    /// <summary>Reads never complete, so any guard with a finite timeout fires.</summary>
    private sealed class StallStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Records which dispose path the wrapper took.</summary>
    private sealed class TrackingStream : Stream
    {
        public bool DisposeCalled;
        public bool DisposeAsyncCalled;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        protected override void Dispose(bool disposing)
        {
            DisposeCalled = true;
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            DisposeAsyncCalled = true;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task IdleTimeoutStream_TimesOutWhenReadMakesNoProgress()
    {
        using var stalled = new StallStream();
        using var guarded = new IdleTimeoutStream(stalled, TimeSpan.FromMilliseconds(50));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            var buffer = new byte[16];
            Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory()));
        });

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Read waited {watch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task IdleTimeoutStream_LeavesProgressingAndCompletedReadsAlone()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
        using var guarded = new IdleTimeoutStream(source, TimeSpan.FromSeconds(30));
        var buffer = new byte[3];

        Assert.Equal(3, await guarded.ReadAsync(buffer.AsMemory()));
        Assert.Equal("abc", Encoding.UTF8.GetString(buffer));
        Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory()));
    }

    [Fact]
    public async Task IdleTimeoutStream_KeepsCallerCancellationAsCancellation()
    {
        using var stalled = new StallStream();
        using var guarded = new IdleTimeoutStream(stalled, TimeSpan.FromSeconds(30));
        using var cancellation = new CancellationTokenSource(20);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            var buffer = new byte[16];
            Assert.Equal(0, await guarded.ReadAsync(buffer.AsMemory(), cancellation.Token));
        });
    }

    [Fact]
    public void IdleTimeoutStream_WrapSkipsTheGuardWhenTimeoutIsDisabled()
    {
        using var source = new MemoryStream();

        Assert.Same(source, IdleTimeoutStream.Wrap(source, TimeSpan.Zero));
        Assert.Same(source, IdleTimeoutStream.Wrap(source, System.Threading.Timeout.InfiniteTimeSpan));
        using (var guarded = IdleTimeoutStream.Wrap(source, TimeSpan.FromSeconds(1)))
            Assert.NotSame(source, guarded);
    }
}
