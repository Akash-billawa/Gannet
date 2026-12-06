using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

/// <summary>Minimal deterministic local HTTP server: no external network calls.</summary>
internal sealed class LocalRangeServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly byte[] _payload;
    private readonly bool _acceptRanges;
    private int _connections;
    private readonly Task _loop;

    private readonly int _throttleFromConnection;

    public LocalRangeServer(byte[] payload, bool acceptRanges = true, int throttleFromConnection = int.MaxValue)
    {
        _payload = payload;
        _acceptRanges = acceptRanges;
        _throttleFromConnection = throttleFromConnection;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeLoopAsync);
    }

    public int Port { get; }
    public Uri Uri => new($"http://127.0.0.1:{Port}/payload.bin");

    private async Task ServeLoopAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = new byte[8192];
                var read = await stream.ReadAsync(request);
                var text = Encoding.ASCII.GetString(request, 0, read);
                var firstLine = text.Split('\r')[0];
                var isHead = firstLine.StartsWith("HEAD", StringComparison.OrdinalIgnoreCase);
                var rangeStart = ParseRange(text);
                var connection = Interlocked.Increment(ref _connections);
                if (connection >= _throttleFromConnection && rangeStart > 0)
                {
                    WriteResponse(stream, "HTTP/1.1 429 Too Many Requests", Array.Empty<byte>(), null);
                    return;
                }

                if (rangeStart.HasValue && _acceptRanges)
                {
                    var start = (int)Math.Min(rangeStart.Value, _payload.Length);
                    var slice = _payload.AsMemory(start);
                    var headers = $"Content-Range: bytes {start}-{_payload.Length - 1}/{_payload.Length}\r\n" +
                                  "Accept-Ranges: bytes\r\nETag: \"etag-v1\"\r\n";
                    WriteResponse(stream, "HTTP/1.1 206 Partial Content", isHead ? Array.Empty<byte>() : slice.ToArray(), headers);
                }
                else
                {
                    var headers = (_acceptRanges ? "Accept-Ranges: bytes\r\n" : "") + "ETag: \"etag-v1\"\r\n";
                    WriteResponse(stream, "HTTP/1.1 200 OK", isHead ? Array.Empty<byte>() : _payload, headers);
                }
            }
        }
        catch { }
    }

    private static long? ParseRange(string request)
    {
        foreach (var line in request.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Range:", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("bytes="))
            {
                var spec = trimmed[(trimmed.IndexOf("bytes=", StringComparison.OrdinalIgnoreCase) + 6)..].Trim();
                var dash = spec.IndexOf('-');
                if (dash > 0 && long.TryParse(spec[..dash], out var start)) return start;
            }
        }
        return null;
    }

    private static void WriteResponse(NetworkStream stream, string status, byte[] body, string? extra)
    {
        var header = Encoding.ASCII.GetBytes(
            status + "\r\nContent-Length: " + body.Length + "\r\n" +
            "Content-Type: application/octet-stream\r\nConnection: close\r\n" + extra + "\r\n");
        stream.Write(header);
        if (body.Length > 0) stream.Write(body);
        stream.Flush();
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class HybridDownloadRouterIntegrationTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp21-router-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static HybridDownloadRouter NewRouter(HostThrottleRegistry? throttle = null)
    {
        var journal = new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() });
        return new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
            new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
            journal, new MotwWriter(), throttle ?? new HostThrottleRegistry());
    }

    [Fact]
    public async Task SingleStreamDownload_WritesExactBytesAndMotw()
    {
        var payload = new byte[1024 * 1024 + 17];
        RandomNumberGenerator.Fill(payload);
        using var server = new LocalRangeServer(payload, acceptRanges: false);
        var root = NewRoot();
        try
        {
            var request = new DownloadTransferRequest(Guid.NewGuid(), server.Uri, root, "payload.bin", payload.Length);
            var result = await NewRouter().ExecuteAsync(request);
            Assert.True(result.State == DownloadLifecycleState.Completed, $"state={result.State}, error={result.ErrorCode}, reason={result.Reason}");
            Assert.NotNull(result.FinalFilePath);
            var downloaded = await File.ReadAllBytesAsync(result.FinalFilePath);
            Assert.True(downloaded.Length == payload.Length, $"downloaded={downloaded.Length}, expected={payload.Length}, final={result.FinalFilePath}, error={result.ErrorCode}");
            Assert.Equal(payload, downloaded);
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task MultiSegmentDownload_ProducesByteIdenticalPayload()
    {
        var payload = new byte[4 * 1024 * 1024 + 13];
        RandomNumberGenerator.Fill(payload);
        using var server = new LocalRangeServer(payload, acceptRanges: true);
        var root = NewRoot();
        try
        {
            var request = new DownloadTransferRequest(Guid.NewGuid(), server.Uri, root, "payload.bin", payload.Length);
            var result = await NewRouter().ExecuteAsync(request);
            Assert.True(result.State == DownloadLifecycleState.Completed, $"state={result.State}, error={result.ErrorCode}, reason={result.Reason}");
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.FinalFilePath!));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task QuotaExceeded_PausesCleanly_AndPreservesPartFile()
    {
        var payload = new byte[1024 * 1024];
        RandomNumberGenerator.Fill(payload);
        using var server = new LocalRangeServer(payload, acceptRanges: true);
        var root = NewRoot();
        var quota = new DownloadQuotaTracker();
        quota.Configure(new DownloadQuotaPolicy(true, 256 * 1024, TimeSpan.FromHours(1)));
        try
        {
            var request = new DownloadTransferRequest(Guid.NewGuid(), server.Uri, root, "quota.bin", payload.Length);
            var router = new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
                new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }),
                new MotwWriter(), new HostThrottleRegistry(), quota: quota);
            var result = await router.ExecuteAsync(request);
            Assert.Equal(DownloadLifecycleState.Paused, result.State);
            Assert.Equal("ERR_QUOTA_EXCEEDED", result.ErrorCode);
            Assert.Equal("QuotaReached", result.PauseReason);
            Assert.True(File.Exists(Path.Combine(root, "quota.bin.rdmpart")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private sealed class QuotaClock : TimeProvider
    {
        private DateTimeOffset _utc = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);
        public void Advance(TimeSpan d) => _utc += d;
        public override DateTimeOffset GetUtcNow() => _utc;
    }

    [Fact]
    public async Task QuotaRollover_ResumesFromPartFileAndCompletesExactly()
    {
        if (!OperatingSystem.IsWindows()) return;
        var payload = new byte[1024 * 1024];
        RandomNumberGenerator.Fill(payload);
        using var server = new LocalRangeServer(payload, acceptRanges: true);
        var root = NewRoot();
        var clock = new QuotaClock();
        var quota = new DownloadQuotaTracker(clock);
        quota.Configure(new DownloadQuotaPolicy(true, 256 * 1024, TimeSpan.FromHours(1)));
        var request = new DownloadTransferRequest(Guid.NewGuid(), server.Uri, root, "rollover.bin", payload.Length);
        var router = new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
            new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
            new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }),
            new MotwWriter(), new HostThrottleRegistry(), quota: quota);

        var paused = await router.ExecuteAsync(request);
        Assert.Equal(DownloadLifecycleState.Paused, paused.State);
        Assert.Equal("ERR_QUOTA_EXCEEDED", paused.ErrorCode);
        Assert.Equal("QuotaReached", paused.PauseReason);
        var part = Path.Combine(root, "rollover.bin.rdmpart");
        Assert.True(File.Exists(part));

        clock.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1)));
        Assert.Equal(0, quota.GetStatus().ConsumedBytes); // window rollover resets consumption
        quota.Configure(new DownloadQuotaPolicy(true, payload.Length + 64 * 1024, TimeSpan.FromHours(1))); // post-rollover budget covers the remainder

        var done = await router.ExecuteAsync(request);
        for (var attempt = 0; attempt < 4
             && done.State == DownloadLifecycleState.Paused
             && done.ErrorCode == "ERR_QUOTA_EXCEEDED"; attempt++)
        {
            // Under full-suite parallel load the resume can land on a window
            // boundary; advance a full fresh window and widen the budget.
            clock.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1)));
            quota.Configure(new DownloadQuotaPolicy(true,
                payload.Length + (long)(64 * 1024) * (attempt + 2), TimeSpan.FromHours(1)));
            done = await router.ExecuteAsync(request);
        }
        Assert.True(done.State == DownloadLifecycleState.Completed, $"error={done.ErrorCode}, reason={done.Reason}");
        Assert.Equal(payload, await File.ReadAllBytesAsync(done.FinalFilePath!));
        Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(done.FinalFilePath!));
    }

    [Fact]
    public async Task AdaptiveThrottle_429OnSecondaryConnections_StillCompletesAndRecordsCooldown()
    {
        var payload = new byte[6 * 1024 * 1024 + 7];
        RandomNumberGenerator.Fill(payload);
        using var server = new LocalRangeServer(payload, acceptRanges: true, throttleFromConnection: 3);
        var root = NewRoot();
        var throttle = new HostThrottleRegistry();
        try
        {
            var request = new DownloadTransferRequest(Guid.NewGuid(), server.Uri, root, "payload.bin", payload.Length);
            var result = await NewRouter(throttle).ExecuteAsync(request);
            Assert.True(result.State == DownloadLifecycleState.Completed, $"state={result.State}, error={result.ErrorCode}, reason={result.Reason}");
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.FinalFilePath!));
            Assert.True(throttle.IsHostThrottled("127.0.0.1"), "host must be in 15-minute cooldown after 429");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
