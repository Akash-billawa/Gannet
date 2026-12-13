using System.Diagnostics;
using Gannet.Core.Networking;

namespace Gannet.Core.Tests.Networking;

// Timer-sensitive: runs in the serial loopback collection so its delay /
// inactivity-window margins are not distorted by parallel test load.
[Collection("LoopbackSerial")]
public sealed class StreamReadTimeoutTests
{
    [Fact]
    public async Task HangingRead_WithShortTimeout_ThrowsDownloadStallTimeoutExceptionWithinBoundedTime()
    {
        await using var stream = new FakeReadStream(
            async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return 0;
            });

        var buffer = new byte[64];
        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<DownloadStallTimeoutException>(async () =>
            await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                stream, buffer, CancellationToken.None, TimeSpan.FromMilliseconds(200))
                .AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
        sw.Stop();

        Assert.IsAssignableFrom<IOException>(ex);
        Assert.Contains("0.2s", ex.Message, StringComparison.Ordinal);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Stall detection took {sw.Elapsed}");
    }

    [Fact]
    public async Task SlowProgressStream_ResetsWindowPerRead_CompletesAllBytes()
    {
        var remaining = 30;
        byte nextValue = 1;
        await using var stream = new FakeReadStream(
            async (buffer, ct) =>
            {
                await Task.Delay(50, ct);
                if (remaining <= 0 || buffer.IsEmpty) return 0;
                buffer.Span[0] = nextValue++;
                remaining--;
                return 1;
            });

        var buffer = new byte[16];
        var received = new List<byte>();
        while (true)
        {
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                stream, buffer, CancellationToken.None, TimeSpan.FromSeconds(1))
                .AsTask().WaitAsync(TimeSpan.FromSeconds(20));
            if (read == 0) break;
            for (var i = 0; i < read; i++) received.Add(buffer[i]);
        }

        Assert.Equal(30, received.Count);
        Assert.Equal(Enumerable.Range(1, 30).Select(i => (byte)i), received);
    }

    [Fact]
    public async Task OuterCancellation_DuringPendingRead_ThrowsOperationCanceledNotStallTimeout()
    {
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stream = new FakeReadStream(
            async (_, ct) =>
            {
                readStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return 0;
            });

        using var outerCts = new CancellationTokenSource();
        var buffer = new byte[64];
        var readTask = StreamReadTimeout.ReadWithInactivityTimeoutAsync(
            stream, buffer, outerCts.Token, TimeSpan.FromSeconds(10)).AsTask();

        await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        outerCts.Cancel();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => readTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsNotType<DownloadStallTimeoutException>(ex);
    }

    private sealed class FakeReadStream(Func<Memory<byte>, CancellationToken, ValueTask<int>> onRead) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            onRead(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            onRead(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
