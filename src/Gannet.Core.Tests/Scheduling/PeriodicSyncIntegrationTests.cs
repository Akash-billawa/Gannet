using System.Net;
using System.Net.Sockets;
using System.Text;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

internal sealed class ETagServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private string _etag = "v1";
    private int _requests;
    private int _notModified;

    public ETagServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }
    public Uri Uri => new($"http://127.0.0.1:{Port}/feed.bin");
    public int Requests => Volatile.Read(ref _requests);
    public int NotModified => Volatile.Read(ref _notModified);
    public void SetETag(string etag) => _etag = etag;

    private async Task ServeAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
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
                var buffer = new byte[8192];
                var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                var text = Encoding.ASCII.GetString(buffer, 0, read);
                Interlocked.Increment(ref _requests);

                var ifNoneMatch = text.Split('\n')
                    .FirstOrDefault(l => l.TrimStart().StartsWith("If-None-Match:", StringComparison.OrdinalIgnoreCase))
                    ?.Split(':', 2)[1].Trim().Trim('"');
                string status;
                string headers;
                if (ifNoneMatch == _etag)
                {
                    Interlocked.Increment(ref _notModified);
                    status = "HTTP/1.1 304 Not Modified";
                    headers = "ETag: \"" + _etag + "\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                }
                else
                {
                    status = "HTTP/1.1 200 OK";
                    headers = "ETag: \"" + _etag + "\"\r\nContent-Length: 4096\r\nConnection: close\r\n\r\n";
                }
                var bytes = Encoding.ASCII.GetBytes(status + "\r\n" + headers);
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
        }
        catch { }
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class PeriodicSyncIntegrationTests
{
    [Fact]
    public async Task ConditionalHead_FirstUpdateThen304ThenV2_EnqueuesOnlyOnChange()
    {
        using var server = new ETagServer();
        using var client = new HttpClient();
        var redirects = new RedirectExecutor(new RedirectPolicy(new UrlGuard()), new EphemeralSessionHeaderStore());
        var executor = new HttpPeriodicSyncExecutor(client: client, redirects: redirects);
        var target = new PeriodicSyncTarget(Guid.NewGuid(), server.Uri.ToString(), Guid.NewGuid(), TimeSpan.FromMinutes(5));

        var first = await executor.CheckAsync(target, null);
        Assert.Equal(SyncOutcome.UpdateDetected, first.Outcome);
        Assert.Equal("\"v1\"", first.ETag);

        var v1 = new ScheduleDefinition(Guid.NewGuid(), "feed", ScheduleKind.PeriodicSync, target.QueueId, true,
            new TimeOnly(0, 0), null, ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly,
            SyncInterval: TimeSpan.FromMinutes(5), TargetUrl: target.Url, LastETag: first.ETag);
        var unchanged = await executor.CheckAsync(target, v1);
        Assert.True(unchanged.Outcome == SyncOutcome.UpToDate,
            $"outcome={unchanged.Outcome} code={unchanged.ErrorCode} reason={unchanged.Reason} requests={server.Requests}");
        Assert.Equal(1, server.NotModified);

        server.SetETag("v2");
        var changed = await executor.CheckAsync(target, v1);
        Assert.Equal(SyncOutcome.UpdateDetected, changed.Outcome);
        Assert.Equal("\"v2\"", changed.ETag);
    }

    [Fact]
    public void SyncIntervalBelowFiveMinutes_IsClampedToFloor()
    {
        var schedule = new ScheduleDefinition(Guid.NewGuid(), "fast", ScheduleKind.PeriodicSync, Guid.NewGuid(), true,
            new TimeOnly(0, 0), null, ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly,
            SyncInterval: TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.FromMinutes(5), schedule.Clamp().SyncInterval);
    }

    [Fact]
    public async Task SsrfTarget_IsRejectedCleanly_WithoutNetworkCall()
    {
        var executor = new HttpPeriodicSyncExecutor();
        var target = new PeriodicSyncTarget(Guid.NewGuid(),
            "http://169.254.169.254/latest/meta-data", Guid.NewGuid(), TimeSpan.FromMinutes(5));
        var result = await executor.CheckAsync(target, null);
        Assert.Equal(SyncOutcome.Failed, result.Outcome);
        Assert.Contains("SSRF", result.ErrorCode, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Engine_EnqueuesTargetQueue_WhenSyncDetectsUpdate()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 1, 0, 0, TimeSpan.Zero));
        var root = ScheduleTestSupport.NewRoot();
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var queues = new RecordingQueueManager();
        var sync = new StubSync(SyncOutcome.UpdateDetected);
        var engine = new ScheduleEngine(new JsonScheduleRepository(store), queues, sync,
            timeProvider: clock, timeZone: TimeZoneInfo.Utc);
        await engine.InitializeAsync();

        var queueId = Guid.NewGuid();
        var schedule = new ScheduleDefinition(Guid.NewGuid(), "feed", ScheduleKind.PeriodicSync, queueId, true,
            new TimeOnly(0, 0), null, ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly,
            SyncInterval: TimeSpan.FromMinutes(5), TargetUrl: "http://127.0.0.1:1/feed.bin",
            LastTriggeredSlotUtc: clock.GetUtcNow().AddMinutes(-6));
        await engine.CreateScheduleAsync(schedule);

        await engine.EvaluateNowAsync();
        Assert.Single(queues.Enqueued);
        Assert.Equal(queueId, queues.Enqueued.Single().QueueId);
        Assert.Empty(queues.Started); // sync enqueues; it does not start the queue
    }

    private sealed class StubSync : IPeriodicSyncExecutor
    {
        private readonly SyncOutcome _outcome;
        public StubSync(SyncOutcome outcome) => _outcome = outcome;
        public Task<PeriodicSyncResult> CheckAsync(PeriodicSyncTarget target, ScheduleDefinition? previous,
            CancellationToken ct = default)
            => Task.FromResult(new PeriodicSyncResult(_outcome, "\"v2\"", null, 4096, null, null));
    }
}
