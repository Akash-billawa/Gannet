using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Core.Tests.Queues;

public class QueueRepositoryTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp41-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task MissingFile_BootstrapsMainQueueAndPersistsEnvelope()
    {
        var root = NewRoot();
        try
        {
            var repo = new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
            var snapshot = await repo.LoadAndNormalizeAsync();
            var main = Assert.Single(snapshot.Queues);
            Assert.Equal(WellKnownQueueIds.MainQueueId, main.Id);
            Assert.True(main.IsBuiltIn);
            Assert.Equal(QueueState.Stopped, main.State);
            Assert.True(File.Exists(Path.Combine(root, "state", "queues.json")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task RoundTrip_PreservesQueuesItemsOrderAndPolicies()
    {
        var root = NewRoot();
        try
        {
            var repo = new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
            var items = Enumerable.Range(0, 3).Select(i => new QueueItemEntry(Guid.NewGuid(), i,
                QueueItemPriority.Normal, QueueItemState.Pending, DateTimeOffset.UtcNow)).ToArray();
            var queue = new DownloadQueueDefinition(Guid.NewGuid(), "Custom", false, QueueState.Stopped,
                new QueuePolicy(4, 64 * 1024), items);
            await repo.SaveAsync(new QueueStoreSnapshot(new[] { queue }, 1));
            var loaded = await repo.LoadAndNormalizeAsync();
            var restored = Assert.Single(loaded.Queues.Where(q => q.Id == queue.Id));
            Assert.Equal("Custom", restored.Name);
            Assert.Equal(4, restored.Policy.MaxConcurrentDownloads);
            Assert.Equal(64 * 1024, restored.Policy.MaxBandwidthBytesPerSecond);
            Assert.Equal(items.Select(i => i.DownloadId), restored.Items.Select(i => i.DownloadId));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task UncleanCrash_RunningAndActiveBecomePaused_NoPostAction()
    {
        var root = NewRoot();
        try
        {
            var repo = new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
            var item = new QueueItemEntry(Guid.NewGuid(), 0, QueueItemPriority.Normal, QueueItemState.Active, DateTimeOffset.UtcNow);
            var queue = new DownloadQueueDefinition(Guid.NewGuid(), "Running", false, QueueState.Running,
                new QueuePolicy(3, null, QueueFailurePolicy.ContinueOnFailure, PostQueueActionKind.ShutdownSystem),
                new[] { item });
            await repo.SaveAsync(new QueueStoreSnapshot(new[] { queue }, 1));
            var loaded = await repo.LoadAndNormalizeAsync();
            var restored = Assert.Single(loaded.Queues.Where(q => q.Id == queue.Id));
            Assert.Equal(QueueState.Paused, restored.State);
            Assert.True(restored.RecoveredFromUncleanShutdown);
            Assert.Equal("UncleanShutdown", restored.PauseReason);
            Assert.Equal(QueueItemState.Paused, Assert.Single(restored.Items).ItemState);
            Assert.Equal(PostQueueActionKind.None, restored.EffectivePostAction);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
