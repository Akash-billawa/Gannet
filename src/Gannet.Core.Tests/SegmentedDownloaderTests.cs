using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests;

public class SegmentedDownloaderTests
{
    private static HttpClient NewClient() => new();

    [Fact]
    public async Task Download_Completes_And_Matches_Hash()
    {
        var length = 8L << 20;
        using var server = new LoopbackHttpServer(length, seed: 7);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var journal = Path.ChangeExtension(target, ".json");
            var downloader = new SegmentedDownloader(client, plan, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var result = await downloader.RunAsync(target);
            Assert.True(result.Completed);

            var expectedHash = TestContent.Sha256Of(length, 7);
            var actualHash = await FileSha256Async(target);
            Assert.Equal(expectedHash, actualHash);
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Download_Resume_After_Cancel_Matches_Hash()
    {
        var length = 16L << 20;
        using var server = new LoopbackHttpServer(length, seed: 11);
        var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var cts = new CancellationTokenSource();
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = new SegmentedDownloader(client, plan, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            first.Progress += p =>
            {
                if (p.Ratio >= 0.7 && !cts.IsCancellationRequested)
                {
                    reached.TrySetResult();
                    cts.Cancel();
                }
            };
            var firstRun = first.RunAsync(target, cts.Token);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
            var r1 = await firstRun.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(r1.Cancelled);
            Assert.False(first.TotalDownloaded >= length);

            var saved = JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journal));
            Assert.NotNull(saved);
            Assert.True(saved.Segments.Sum(s => s.Downloaded) > 0, "journal must carry progress");

            var resumed = new SegmentedDownloader(client, saved!, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var r2 = await resumed.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(r2.Completed);

            var expectedHash = TestContent.Sha256Of(length, 11);
            var actualHash = await FileSha256Async(target);
            Assert.Equal(expectedHash, actualHash);
        }
        finally
        {
            client.Dispose();
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_ServerWithoutRanges_UsesSingleSegment()
    {
        var length = 1L << 20;
        using var server = new LoopbackHttpServer(length, seed: 3, supportRange: false);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.False(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var downloader = new SegmentedDownloader(client, plan, Path.ChangeExtension(target, ".json"));
            var result = await downloader.RunAsync(target);
            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 3), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Probe_Reads_ContentDisposition_FileName()
    {
        using var server = new LoopbackHttpServer(1L << 20, seed: 5,
            contentDisposition: "attachment; filename=\"drive-name.zip\"");
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal("drive-name.zip", plan.FileName);
    }

    [Fact]
    public async Task Probe_Sanitizes_ContentDisposition_Path()
    {
        using var server = new LoopbackHttpServer(1L << 20, seed: 6,
            contentDisposition: "attachment; filename=\"..\\nested\\drive-name.zip\"");
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal("drive-name.zip", plan.FileName);
    }

    [Fact]
    public async Task Probe_With_Clen_Param_Succeeds_When_Head_Fails()
    {
        using var client = NewClient();
        // Bogus non-existent host or 404 URL that has clen in query or path
        var testUrl = new Uri("https://127.0.0.1:65530/videoplayback?itag=137&clen=45234120");
        var plan = await SegmentedDownloader.ProbeAsync(client, testUrl);
        Assert.Equal(45234120L, plan.TotalSize);
        Assert.True(plan.AcceptRanges);
        Assert.NotEmpty(plan.Segments);

        var pathUrl = new Uri("https://127.0.0.1:65530/videoplayback/itag/137/clen/98765432/");
        var pathPlan = await SegmentedDownloader.ProbeAsync(client, pathUrl);
        Assert.Equal(98765432L, pathPlan.TotalSize);
        Assert.True(pathPlan.AcceptRanges);
    }

    [Fact]
    public async Task Download_WithHttp2Preference_FallsBackToHttp11()
    {
        var length = 4L << 20;
        using var server = new LoopbackHttpServer(length, seed: 41);
        using var client = HttpProtocol.Configure(new HttpClient());
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var journal = Path.ChangeExtension(target, ".json");
            var downloader = new SegmentedDownloader(client, plan, journal,
                new SegmentedDownloaderOptions { ConnectionCount = 4 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 41), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Download_Waits_Out_A_Transient_Target_Lock()
    {
        var length = 2L << 20;
        using var server = new LoopbackHttpServer(length, seed: 17);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            // An external holder (scanner, indexer, VM player) that lets go after
            // a moment: every write open fails with a sharing violation until the
            // foreign handle closes.
            var holder = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
            var release = Task.Run(async () =>
            {
                await Task.Delay(300);
                holder.Dispose();
            });

            var downloader = new SegmentedDownloader(client, plan, journal,
                new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var result = await downloader.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(60));
            await release;

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 17), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_StallTimeout_FaultsWithStalledMessageWithinBoundedTime()
    {
        var originalTimeout = SegmentedDownloader.SegmentReadInactivityTimeout;
        SegmentedDownloader.SegmentReadInactivityTimeout = TimeSpan.FromSeconds(2);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverStopCts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!serverStopCts.IsCancellationRequested)
            {
                TcpClient? conn = null;
                try
                {
                    conn = await listener.AcceptTcpClientAsync(serverStopCts.Token);
                    _ = Task.Run(async () =>
                    {
                        using (conn)
                        await using (var net = conn.GetStream())
                        {
                            var reqBuf = new byte[4096];
                            _ = await net.ReadAsync(reqBuf, serverStopCts.Token);
                            var headers = Encoding.ASCII.GetBytes(
                                "HTTP/1.1 200 OK\r\nContent-Length: 1048576\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n");
                            await net.WriteAsync(headers, serverStopCts.Token);
                            var partial = new byte[1024];
                            Array.Fill(partial, (byte)0x5A);
                            await net.WriteAsync(partial, serverStopCts.Token);
                            await net.FlushAsync(serverStopCts.Token);
                            try { await Task.Delay(Timeout.Infinite, serverStopCts.Token); } catch (OperationCanceledException) { }
                        }
                    }, serverStopCts.Token);
                }
                catch (OperationCanceledException)
                {
                    conn?.Dispose();
                    break;
                }
                catch
                {
                    conn?.Dispose();
                }
            }
        });

        var target = Path.Combine(Path.GetTempPath(), $"gannet-stall-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            var plan = SegmentedDownloader.BuildPlan(
                new Uri($"http://127.0.0.1:{port}/stalled.bin"),
                1048576,
                acceptRanges: false,
                etag: null,
                lastModified: null);
            var downloader = new SegmentedDownloader(
                client,
                plan,
                journal,
                new SegmentedDownloaderOptions { ConnectionCount = 1 });

            var ex = await Assert.ThrowsAsync<DownloadStallTimeoutException>(
                () => downloader.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(15)));

            Assert.IsAssignableFrom<IOException>(ex);
            Assert.Contains("Download stalled: no data received for 2s", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            SegmentedDownloader.SegmentReadInactivityTimeout = originalTimeout;
            serverStopCts.Cancel();
            try { listener.Stop(); } catch { }
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task HeadersStall_FaultsWithStallTimeoutWithinBoundedTime()
    {
        var originalTimeout = SegmentedDownloader.SegmentReadInactivityTimeout;
        SegmentedDownloader.SegmentReadInactivityTimeout = TimeSpan.FromSeconds(2);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverStopCts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!serverStopCts.IsCancellationRequested)
            {
                TcpClient? conn = null;
                try
                {
                    conn = await listener.AcceptTcpClientAsync(serverStopCts.Token);
                    _ = Task.Run(async () =>
                    {
                        using (conn)
                        await using (var net = conn.GetStream())
                        {
                            var reqBuf = new byte[4096];
                            _ = await net.ReadAsync(reqBuf, serverStopCts.Token);
                            try { await Task.Delay(Timeout.Infinite, serverStopCts.Token); } catch (OperationCanceledException) { }
                        }
                    }, serverStopCts.Token);
                }
                catch (OperationCanceledException)
                {
                    conn?.Dispose();
                    break;
                }
                catch
                {
                    conn?.Dispose();
                }
            }
        });

        var target = Path.Combine(Path.GetTempPath(), $"gannet-headers-stall-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            var plan = SegmentedDownloader.BuildPlan(
                new Uri($"http://127.0.0.1:{port}/headers-stall.bin"),
                1048576,
                acceptRanges: false,
                null,
                null);
            var downloader = new SegmentedDownloader(
                client,
                plan,
                journal,
                new SegmentedDownloaderOptions { ConnectionCount = 1 });

            var ex = await Assert.ThrowsAsync<DownloadStallTimeoutException>(
                () => downloader.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(15)));

            Assert.Contains("no data received for 2s", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            SegmentedDownloader.SegmentReadInactivityTimeout = originalTimeout;
            serverStopCts.Cancel();
            try { listener.Stop(); } catch { }
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task ReadInactivityOverride_LongGapCompletesDespiteShortDefault()
    {
        var originalTimeout = SegmentedDownloader.SegmentReadInactivityTimeout;
        SegmentedDownloader.SegmentReadInactivityTimeout = TimeSpan.FromSeconds(1);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverStopCts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            try
            {
                using var conn = await listener.AcceptTcpClientAsync(serverStopCts.Token);
                await using var net = conn.GetStream();
                var reqBuf = new byte[4096];
                _ = await net.ReadAsync(reqBuf, serverStopCts.Token);
                var headers = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 8192\r\nConnection: close\r\n\r\n");
                await net.WriteAsync(headers, serverStopCts.Token);
                var firstChunk = new byte[1024];
                Array.Fill(firstChunk, (byte)0x41);
                await net.WriteAsync(firstChunk, serverStopCts.Token);
                await net.FlushAsync(serverStopCts.Token);

                await Task.Delay(TimeSpan.FromSeconds(3), serverStopCts.Token);

                var remainingChunk = new byte[7168];
                Array.Fill(remainingChunk, (byte)0x42);
                await net.WriteAsync(remainingChunk, serverStopCts.Token);
                await net.FlushAsync(serverStopCts.Token);
            }
            catch (OperationCanceledException) { }
        });

        var target = Path.Combine(Path.GetTempPath(), $"gannet-override-gap-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            var plan = SegmentedDownloader.BuildPlan(
                new Uri($"http://127.0.0.1:{port}/long-gap.bin"),
                8192,
                acceptRanges: false,
                null,
                null);
            var downloader = new SegmentedDownloader(
                client,
                plan,
                journal,
                new SegmentedDownloaderOptions
                {
                    ConnectionCount = 1,
                    ReadInactivityTimeoutOverride = TimeSpan.FromSeconds(10)
                });

            var result = await downloader.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(result.Completed);
            Assert.Equal(8192, new FileInfo(target).Length);
        }
        finally
        {
            SegmentedDownloader.SegmentReadInactivityTimeout = originalTimeout;
            serverStopCts.Cancel();
            try { listener.Stop(); } catch { }
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_OuterCancellation_StillReturnsCancelledBeforeStallTimeout()
    {
        var originalTimeout = SegmentedDownloader.SegmentReadInactivityTimeout;
        SegmentedDownloader.SegmentReadInactivityTimeout = TimeSpan.FromSeconds(10);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverStopCts = new CancellationTokenSource();
        var partialSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverTask = Task.Run(async () =>
        {
            try
            {
                using var conn = await listener.AcceptTcpClientAsync(serverStopCts.Token);
                await using var net = conn.GetStream();
                var reqBuf = new byte[4096];
                _ = await net.ReadAsync(reqBuf, serverStopCts.Token);
                var headers = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 1048576\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n");
                await net.WriteAsync(headers, serverStopCts.Token);
                await net.WriteAsync(new byte[512], serverStopCts.Token);
                await net.FlushAsync(serverStopCts.Token);
                partialSent.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, serverStopCts.Token); } catch (OperationCanceledException) { }
            }
            catch { }
        });

        var target = Path.Combine(Path.GetTempPath(), $"gannet-cancel-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            var plan = SegmentedDownloader.BuildPlan(
                new Uri($"http://127.0.0.1:{port}/cancel.bin"),
                1048576,
                acceptRanges: false,
                etag: null,
                lastModified: null);
            var downloader = new SegmentedDownloader(
                client,
                plan,
                journal,
                new SegmentedDownloaderOptions { ConnectionCount = 1 });

            using var outerCts = new CancellationTokenSource();
            var runTask = downloader.RunAsync(target, outerCts.Token);
            await partialSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
            outerCts.Cancel();

            var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(result.Cancelled);
            Assert.False(result.Completed);
        }
        finally
        {
            SegmentedDownloader.SegmentReadInactivityTimeout = originalTimeout;
            serverStopCts.Cancel();
            try { listener.Stop(); } catch { }
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_OuterCancellationWithIOException_ReturnsCancelledWithoutThrowing()
    {
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new AbortOnCancelRangeSource(readStarted);
        var target = Path.Combine(Path.GetTempPath(), $"gannet-abort-cancel-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            var plan = SegmentedDownloader.BuildPlan(
                new Uri("http://127.0.0.1/aborted.bin"),
                1048576,
                acceptRanges: false,
                etag: null,
                lastModified: null);
            var downloader = new SegmentedDownloader(
                source,
                plan,
                journal,
                new SegmentedDownloaderOptions { ConnectionCount = 1 });

            using var outerCts = new CancellationTokenSource();
            var runTask = downloader.RunAsync(target, outerCts.Token);
            await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            outerCts.Cancel();

            var result = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(result.Cancelled);
            Assert.False(result.Completed);
        }
        finally
        {
            TryDelete(target);
            TryDelete(journal);
        }
    }

    private sealed class AbortOnCancelRangeSource(TaskCompletionSource readStarted) : IFileRangeSource
    {
        public Task<Stream> OpenAsync(long from, long to, CancellationToken ct)
            => Task.FromResult<Stream>(new AbortOnCancelStream(readStarted));
    }

    private sealed class AbortOnCancelStream(TaskCompletionSource readStarted) : Stream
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
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            readStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw new IOException("connection aborted");
            }
            return 0;
        }
    }

    private static async Task<string> FileSha256Async(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
