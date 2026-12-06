using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Core.Tests.Queues;

public class QueueManagerOrderingAndPolicyTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp41-order-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static QueueManager NewManager(IQueueDownloadExecutor? executor = null,
        HierarchicalBandwidthLimiter? bandwidth = null, IQueueRepository? repository = null)
        => new(repository ?? new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = NewRoot() })),
            executor ?? new StubExecutor(), bandwidth: bandwidth);

    [Fact]
    public async Task Crud_MainQueueProtected_PendingItemsRelocated()
    {
        var manager = NewManager();
        await manager.InitializeAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.DeleteQueueAsync(WellKnownQueueIds.MainQueueId));
        var custom = await manager.CreateQueueAsync("Custom");
        var id = Guid.NewGuid();
        await manager.EnqueueAsync(custom.Id, id);
        await manager.DeleteQueueAsync(custom.Id);
        var main = manager.GetQueue(WellKnownQueueIds.MainQueueId)!;
        Assert.Contains(main.Items, i => i.DownloadId == id);
        Assert.Null(manager.GetQueue(custom.Id));
    }

    [Fact]
    public async Task SingleMembership_RejectsDuplicateDownloadAcrossQueues()
    {
        var manager = NewManager();
        await manager.InitializeAsync();
        var a = await manager.CreateQueueAsync("A");
        var b = await manager.CreateQueueAsync("B");
        var id = Guid.NewGuid();
        await manager.EnqueueAsync(a.Id, id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.EnqueueAsync(b.Id, id));
    }

    [Fact]
    public async Task ReorderAndPriority_PersistContiguousOrder_AndHighWins()
    {
        var manager = NewManager();
        await manager.InitializeAsync();
        var q = await manager.CreateQueueAsync("Order");
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in ids) await manager.EnqueueAsync(q.Id, id);
        await manager.MoveToTopAsync(q.Id, ids[3]);
        var after = manager.GetQueue(q.Id)!.Items.OrderBy(i => i.OrderIndex).ToArray();
        Assert.Equal(ids[3], after[0].DownloadId);
        Assert.Equal(Enumerable.Range(0, 4), after.Select(i => i.OrderIndex));
        await manager.SetItemPriorityAsync(q.Id, ids[0], QueueItemPriority.High);
        var high = manager.GetQueue(q.Id)!.Items.First(i => i.DownloadId == ids[0]);
        Assert.Equal(QueueItemPriority.High, high.Priority);
    }

    [Fact]
    public async Task SchedulingOrder_PrioritizesHighOverNormalOverLow_WithManualOrderTieBreaker()
    {
        var executor = new FakeQueueExecutor(); // non-blocking, 1-in-flight per queue below
        var manager = NewManager(executor);
        await manager.InitializeAsync();
        var q = await manager.CreateQueueAsync("Order", new QueuePolicy(1));

        var low = Guid.NewGuid();
        var normalA = Guid.NewGuid();
        var normalB = Guid.NewGuid();
        var high = Guid.NewGuid();
        await manager.EnqueueAsync(q.Id, low, QueueItemPriority.Low);
        await manager.EnqueueAsync(q.Id, normalA);
        await manager.EnqueueAsync(q.Id, normalB);
        await manager.EnqueueAsync(q.Id, high, QueueItemPriority.High);
        await manager.MoveToTopAsync(q.Id, normalB); // manual tie-breaker among Normal

        await manager.StartQueueAsync(q.Id);
        await QueueTestSync.WaitUntilAsync(() => executor.StartedCount == 4, "all four items executed");

        Assert.Equal(new[] { high, normalB, normalA, low }, executor.Started);
        Assert.Equal(Enumerable.Range(0, 4), manager.GetQueue(q.Id)!.Items.Select(i => i.OrderIndex));
    }

    [Fact]
    public async Task Policy_ClampsConcurrencyToGlobalCeiling_AndUpdatesHierarchicalBandwidthLimiterLive()
    {
        var bandwidth = new HierarchicalBandwidthLimiter();
        var manager = NewManager(bandwidth: bandwidth);
        await manager.InitializeAsync();

        var q = await manager.CreateQueueAsync("Clamp", new QueuePolicy(999, -5));
        Assert.Equal(10, q.Policy.MaxConcurrentDownloads);
        Assert.Null(q.Policy.MaxBandwidthBytesPerSecond);
        Assert.Null(bandwidth.GetOrCreateQueueLimiter(q.Id).LimitBytesPerSecond);

        await manager.UpdatePolicyAsync(q.Id, new QueuePolicy(4, 2048));
        Assert.Equal(4, manager.GetQueue(q.Id)!.Policy.MaxConcurrentDownloads);
        Assert.Equal(2048, bandwidth.GetOrCreateQueueLimiter(q.Id).LimitBytesPerSecond);

        await manager.UpdatePolicyAsync(q.Id, new QueuePolicy(2, null));
        Assert.Null(bandwidth.GetOrCreateQueueLimiter(q.Id).LimitBytesPerSecond);
    }

    [Fact]
    public async Task GlobalGovernor_NeverExceedsTenAcrossQueues_LeaseIdempotent()
    {
        var governor = new GlobalConcurrencyGovernor();
        var leases = new List<IAsyncDisposable>();
        for (var i = 0; i < 10; i++) leases.Add(await governor.AcquireSlotAsync());
        Assert.Equal(10, governor.ActiveCount);
        Assert.False(governor.TryAcquireSlot(out var extra));
        Assert.Null(extra);
        await leases[0].DisposeAsync();
        await leases[0].DisposeAsync(); // idempotent
        Assert.Equal(9, governor.ActiveCount);
        Assert.True(governor.TryAcquireSlot(out var replacement));
        await replacement!.DisposeAsync();
        foreach (var l in leases.Skip(1)) await l.DisposeAsync();
        Assert.Equal(0, governor.ActiveCount);
    }

    [Fact]
    public async Task GlobalConcurrencyGovernor_ThreeQueuesAtCap5_NeverExceedsGlobalCap10()
    {
        var executor = new FakeQueueExecutor(block: true);
        var manager = NewManager(executor, repository: new InMemoryQueueRepository());
        await manager.InitializeAsync();

        var queues = await Task.WhenAll(Enumerable.Range(0, 3)
            .Select(i => manager.CreateQueueAsync($"Q{i}", new QueuePolicy(5))));
        var items = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToArray();
        for (var q = 0; q < 3; q++)
            for (var j = 0; j < 10; j++)
                await manager.EnqueueAsync(queues[q].Id, items[q * 10 + j]);

        foreach (var q in queues) await manager.StartQueueAsync(q.Id);

        await QueueTestSync.WaitUntilAsync(() => executor.Peak >= 10, "10 global slots occupied", TimeSpan.FromSeconds(30));
        Assert.Equal(10, executor.Peak);
        Assert.True(executor.Peak <= 10, $"peak={executor.Peak} exceeded global cap");

        executor.Release();
        await QueueTestSync.WaitUntilAsync(
            () => queues.All(q => manager.GetQueue(q.Id)!.State == QueueState.Stopped),
            "all three queues drained", TimeSpan.FromSeconds(30));
        Assert.True(executor.Peak <= 10, $"peak={executor.Peak} exceeded global cap");
    }

    private sealed class StubExecutor : IQueueDownloadExecutor
    {
        public Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default)
            => Task.FromResult(new DownloadExecutionResult(DownloadLifecycleState.Completed, "x.bin", 1));
    }
}
