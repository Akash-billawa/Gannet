using System.Security.Cryptography;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Gannet.Core.Security;
using Gannet.Core.Tests.EngineTests;
using Xunit;

namespace Gannet.Core.Tests.Queues;

/// <summary>WP-4.1 end-to-end: a real 4-file queue driven through the hardened
/// router against in-process loopback HTTP servers (no external network).</summary>
public class QueueManagerRouterIntegrationTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp41-loopback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task FourFileQueue_MaxConcurrent2_PeakIs2_ExactSha256AndMotw()
    {
        if (!OperatingSystem.IsWindows()) return; // NTFS ZoneId stream

        var payloads = Enumerable.Range(0, 4)
            .Select(_ => RandomNumberGenerator.GetBytes(64 * 1024 + 31))
            .ToArray();
        var servers = payloads.Select(p => new LocalRangeServer(p, acceptRanges: false)).ToArray();
        var root = NewRoot();
        try
        {
            var journalRoot = NewRoot();
            var router = new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
                new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(new PersistenceOptions { DataRootPath = journalRoot }),
                new MotwWriter(), new HostThrottleRegistry());

            var requests = new Dictionary<Guid, DownloadTransferRequest>();
            for (var i = 0; i < 4; i++)
                requests[PayloadId(i)] = new DownloadTransferRequest(
                    PayloadId(i), servers[i].Uri, root, $"file{i}.bin", payloads[i].Length);

            var inner = new HybridRouterQueueExecutor(router, id => requests[id]);
            var counting = new CountingExecutor(inner);
            var manager = new QueueManager(
                new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = NewRoot() })),
                counting);
            var completions = 0;
            manager.QueueCompleted += (_, _) => Interlocked.Increment(ref completions);

            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Loopback", new QueuePolicy(2));
            foreach (var id in requests.Keys) await manager.EnqueueAsync(q.Id, id);

            await manager.StartQueueAsync(q.Id);
            try
            {
                await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                    "queue drained", TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException)
            {
                var s = manager.GetQueue(q.Id)!;
                throw new TimeoutException("state=" + s.State + " items=" +
                    string.Join(",", s.Items.Select(i => i.ItemState + ":" + i.LastErrorCode)) +
                    " peak=" + counting.Peak);
            }

            Assert.Equal(2, counting.Peak);
            Assert.True(counting.Peak <= 2, $"peak={counting.Peak}");

            var state = manager.GetQueue(q.Id)!;
            Assert.Equal(4, state.Items.Count(i => i.ItemState == QueueItemState.Completed));
            Assert.Equal(1, completions);

            var motw = new MotwWriter();
            for (var i = 0; i < 4; i++)
            {
                var path = Path.Combine(root, $"file{i}.bin");
                Assert.True(File.Exists(path), $"missing {path}");
                Assert.Equal(payloads[i], await File.ReadAllBytesAsync(path));
                Assert.Equal(3, await motw.ReadZoneIdAsync(path));
            }
        }
        finally
        {
            foreach (var s in servers) s.Dispose();
            TryDelete(root);
        }
    }

    private static Guid PayloadId(int index)
        => Guid.Parse($"00000000-0000-0000-0000-{index + 1:000000000000}");

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, true); } catch { }
    }

    private sealed class CountingExecutor : IQueueDownloadExecutor
    {
        private readonly IQueueDownloadExecutor _inner;
        private int _active;
        private int _peak;

        public CountingExecutor(IQueueDownloadExecutor inner) => _inner = inner;
        public int Peak => Volatile.Read(ref _peak);

        public async Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default)
        {
            var now = Interlocked.Increment(ref _active);
            int seen;
            while ((seen = Volatile.Read(ref _peak)) < now)
                Interlocked.CompareExchange(ref _peak, now, seen);
            try { return await _inner.ExecuteAsync(downloadId, ct).ConfigureAwait(false); }
            finally { Interlocked.Decrement(ref _active); }
        }
    }
}
