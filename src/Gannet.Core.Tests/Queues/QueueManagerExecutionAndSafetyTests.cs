using System.Collections.Concurrent;
using Gannet.Core.Engine;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Core.Tests.Queues;

public class QueueManagerExecutionAndSafetyTests
{
    private static (QueueManager Manager, string Root) NewManager(IQueueDownloadExecutor executor)
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp41-exec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var manager = new QueueManager(
            new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root })),
            executor);
        return (manager, root);
    }

    private sealed class CompletionRecorder
    {
        public readonly ConcurrentQueue<QueueCompletedEventArgs> Events = new();
        public void Hook(QueueManager m) => m.QueueCompleted += (_, e) => Events.Enqueue(e);
        public int Count => Events.Count;
        public QueueCompletedEventArgs Single => Assert.Single(Events);
    }

    [Fact]
    public async Task MainQueue_IsProtected_AndDrainsThroughTheSameExecutionPath()
    {
        var executor = new FakeQueueExecutor(block: false);
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var main = manager.GetQueue(WellKnownQueueIds.MainQueueId);
            Assert.NotNull(main);
            Assert.Equal(WellKnownQueueIds.MainQueueName, main!.Name);
            Assert.True(main.IsBuiltIn);

            var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
            foreach (var id in ids) await manager.EnqueueAsync(WellKnownQueueIds.MainQueueId, id);

            await manager.StartQueueAsync(WellKnownQueueIds.MainQueueId);
            await QueueTestSync.WaitUntilAsync(
                () => manager.GetQueue(WellKnownQueueIds.MainQueueId)!.State == QueueState.Stopped,
                "main queue drained", TimeSpan.FromSeconds(10));

            Assert.Equal(3, executor.StartedCount);
            var drained = manager.GetQueue(WellKnownQueueIds.MainQueueId)!;
            Assert.All(drained.Items, item => Assert.Equal(QueueItemState.Completed, item.ItemState));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => manager.DeleteQueueAsync(WellKnownQueueIds.MainQueueId));
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task StartQueue_RespectsPerQueueConcurrencyLimit_AndDrainsAllItems()
    {
        var executor = new FakeQueueExecutor(block: true);
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Limit", new QueuePolicy(2));
            var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
            foreach (var id in ids) await manager.EnqueueAsync(q.Id, id);

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => executor.Peak >= 2, "two items in flight");
            Assert.Equal(2, executor.Peak);

            executor.Release();
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                "queue drained", TimeSpan.FromSeconds(10));

            Assert.Equal(6, executor.StartedCount);
            Assert.True(executor.Peak <= 2, $"peak={executor.Peak}");
            Assert.All(manager.GetQueue(q.Id)!.Items, i => Assert.Equal(QueueItemState.Completed, i.ItemState));
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task DiskFullError_PausesEntireQueueImmediately_WithoutAttemptingRemainingItems()
    {
        var offender = Guid.NewGuid();
        var executor = new FakeQueueExecutor(id => id == offender
            ? new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_DISK_FULL")
            : FakeQueueExecutor.Done(id));
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Disk", new QueuePolicy(1));
            await manager.EnqueueAsync(q.Id, offender);
            for (var i = 0; i < 4; i++) await manager.EnqueueAsync(q.Id, Guid.NewGuid());

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Paused,
                "disk-full pause");

            var state = manager.GetQueue(q.Id)!;
            Assert.Equal("DiskFull", state.PauseReason);
            Assert.Equal(1, executor.StartedCount);
            Assert.Equal(QueueItemState.Failed, state.Items.Single(i => i.DownloadId == offender).ItemState);
            Assert.Equal(4, state.Items.Count(i => i.ItemState == QueueItemState.Pending));
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task QuotaReached_PausesEntireQueue_PreservesItemOrderForLaterResume()
    {
        var first = Guid.NewGuid();
        var quotaPaused = true;
        var executor = new FakeQueueExecutor(id => id == first && quotaPaused
            ? new DownloadExecutionResult(DownloadLifecycleState.Paused, null, 0,
                "ERR_QUOTA_EXCEEDED", null, "QuotaReached")
            : FakeQueueExecutor.Done(id));
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Quota", new QueuePolicy(1));
            var second = Guid.NewGuid();
            var third = Guid.NewGuid();
            await manager.EnqueueAsync(q.Id, first);
            await manager.EnqueueAsync(q.Id, second);
            await manager.EnqueueAsync(q.Id, third);

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Paused,
                "quota pause");

            var paused = manager.GetQueue(q.Id)!;
            Assert.Equal("QuotaReached", paused.PauseReason);
            Assert.Equal(QueueItemState.Paused, paused.Items.Single(i => i.DownloadId == first).ItemState);
            Assert.Equal(0, paused.Items.Single(i => i.DownloadId == first).OrderIndex);
            Assert.Equal(1, executor.StartedCount);

            quotaPaused = false;
            await manager.ResumeQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                "queue drained after rollover", TimeSpan.FromSeconds(10));

            // The quota-paused item is deliberately re-attempted after rollover,
            // then the remaining items continue in their original order.
            Assert.Equal(new[] { first, first, second, third }, executor.Started);
            Assert.All(manager.GetQueue(q.Id)!.Items, i => Assert.Equal(QueueItemState.Completed, i.ItemState));
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task ItemFailure_ContinueOnFailure_CompletesRemainingAndSuppressesShutdownWhenAllSucceededRequired()
    {
        var offender = Guid.NewGuid();
        var executor = new FakeQueueExecutor(id => id == offender
            ? new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_HASH_MISMATCH")
            : FakeQueueExecutor.Done(id));
        var (manager, root) = NewManager(executor);
        var recorder = new CompletionRecorder();
        recorder.Hook(manager);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Continue", new QueuePolicy(1, null,
                QueueFailurePolicy.ContinueOnFailure, PostQueueActionKind.ShutdownSystem, true));
            await manager.EnqueueAsync(q.Id, offender);
            await manager.EnqueueAsync(q.Id, Guid.NewGuid());
            await manager.EnqueueAsync(q.Id, Guid.NewGuid());

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                "queue drained");

            Assert.Equal(3, executor.StartedCount);
            var state = manager.GetQueue(q.Id)!;
            Assert.Equal(1, state.Items.Count(i => i.ItemState == QueueItemState.Failed));
            Assert.Equal(2, state.Items.Count(i => i.ItemState == QueueItemState.Completed));
            Assert.Equal(1, recorder.Count);
            var completion = recorder.Single;
            Assert.Equal(1, completion.FailedCount);
            Assert.Equal(PostQueueActionKind.None, completion.EffectivePostAction);
            Assert.False(completion.RequiresCancellableCountdown);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task ItemFailure_StopQueueOnFailure_HaltsRemainingAndSuppressesPostAction()
    {
        var offender = Guid.NewGuid();
        var executor = new FakeQueueExecutor(id => id == offender
            ? new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0, "ERR_AUTH_FAILED")
            : FakeQueueExecutor.Done(id));
        var (manager, root) = NewManager(executor);
        var recorder = new CompletionRecorder();
        recorder.Hook(manager);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Stop", new QueuePolicy(1, null,
                QueueFailurePolicy.StopQueueOnFailure, PostQueueActionKind.ShutdownSystem, true));
            await manager.EnqueueAsync(q.Id, offender);
            for (var i = 0; i < 4; i++) await manager.EnqueueAsync(q.Id, Guid.NewGuid());

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                "queue stopped on failure");

            Assert.Equal(1, executor.StartedCount);
            var state = manager.GetQueue(q.Id)!;
            Assert.Equal(4, state.Items.Count(i => i.ItemState == QueueItemState.Canceled));
            Assert.Equal(0, recorder.Count);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task ManualStopOrPause_NeverFiresQueueCompletedOrPostQueueAction()
    {
        var executor = new FakeQueueExecutor(block: true);
        var (manager, root) = NewManager(executor);
        var recorder = new CompletionRecorder();
        recorder.Hook(manager);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Manual", new QueuePolicy(2, null,
                QueueFailurePolicy.ContinueOnFailure, PostQueueActionKind.ShutdownSystem, true));
            for (var i = 0; i < 4; i++) await manager.EnqueueAsync(q.Id, Guid.NewGuid());

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => executor.Peak >= 2, "two items in flight");
            await manager.PauseQueueAsync(q.Id);
            executor.Release();
            await QueueTestSync.WaitUntilAsync(() => executor.Active == 0, "workers quiesced");
            Assert.Equal(QueueState.Paused, manager.GetQueue(q.Id)!.State);
            Assert.Equal(0, recorder.Count);

            await manager.StopQueueAsync(q.Id);
            Assert.Equal(QueueState.Stopped, manager.GetQueue(q.Id)!.State);
            Assert.Equal(0, recorder.Count);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task NaturalCompletion_WithShutdownPolicy_EmitsQueueCompletedWith60sCountdownRequired()
    {
        var executor = new FakeQueueExecutor();
        var (manager, root) = NewManager(executor);
        var recorder = new CompletionRecorder();
        recorder.Hook(manager);
        try
        {
            await manager.InitializeAsync();
            var q = await manager.CreateQueueAsync("Power", new QueuePolicy(2, null,
                QueueFailurePolicy.ContinueOnFailure, PostQueueActionKind.ShutdownSystem, true));
            for (var i = 0; i < 4; i++) await manager.EnqueueAsync(q.Id, Guid.NewGuid());

            await manager.StartQueueAsync(q.Id);
            await QueueTestSync.WaitUntilAsync(() => manager.GetQueue(q.Id)!.State == QueueState.Stopped,
                "queue drained", TimeSpan.FromSeconds(10));

            // The QueueCompleted event can lag the state transition under full-suite
            // load; wait for the event instead of asserting immediately.
            await QueueTestSync.WaitUntilAsync(() => recorder.Count == 1,
                "QueueCompleted event", TimeSpan.FromSeconds(10));
            Assert.Equal(1, recorder.Count);
            var completion = recorder.Single;
            Assert.Equal(4, completion.CompletedCount);
            Assert.Equal(0, completion.FailedCount);
            Assert.Equal(PostQueueActionKind.ShutdownSystem, completion.EffectivePostAction);
            Assert.True(completion.RequiresCancellableCountdown);
            Assert.Equal(TimeSpan.FromSeconds(60), completion.CountdownDuration);

            var state = manager.GetQueue(q.Id)!;
            Assert.True(state.RequiresCancellableCountdown);
            Assert.Equal(TimeSpan.FromSeconds(60), state.CountdownDuration);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task StopAllQueuesAsync_GracefulShutdown_PausesActiveItemsAndPersistsAtomically()
    {
        var executor = new FakeQueueExecutor(block: true);
        var (manager, root) = NewManager(executor);
        var recorder = new CompletionRecorder();
        recorder.Hook(manager);
        try
        {
            await manager.InitializeAsync();
            var a = await manager.CreateQueueAsync("A", new QueuePolicy(2));
            var b = await manager.CreateQueueAsync("B", new QueuePolicy(2));
            for (var i = 0; i < 3; i++)
            {
                await manager.EnqueueAsync(a.Id, Guid.NewGuid());
                await manager.EnqueueAsync(b.Id, Guid.NewGuid());
            }

            await manager.StartQueueAsync(a.Id);
            await manager.StartQueueAsync(b.Id);
            await QueueTestSync.WaitUntilAsync(() => executor.Peak >= 4, "four items in flight");

            await manager.StopAllQueuesAsync(TimeSpan.FromSeconds(3));
            executor.Release();
            await QueueTestSync.WaitUntilAsync(() => executor.Active == 0, "workers quiesced");

            Assert.Equal(QueueState.Stopped, manager.GetQueue(a.Id)!.State);
            Assert.Equal(QueueState.Stopped, manager.GetQueue(b.Id)!.State);
            Assert.Equal(0, recorder.Count);
            Assert.Contains(manager.GetQueue(a.Id)!.Items, i => i.ItemState == QueueItemState.Paused);
            Assert.Contains(manager.GetQueue(b.Id)!.Items, i => i.ItemState == QueueItemState.Paused);

            var raw = await File.ReadAllTextAsync(Path.Combine(root, "state", "queues.json"));
            Assert.Contains(a.Id.ToString(), raw);
            Assert.Contains(b.Id.ToString(), raw);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task MainQueue_PauseResumeAndRestart_PreservesDefinitionAndCompletedItems()
    {
        var executor = new FakeQueueExecutor(block: true);
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var ids = Enumerable.Range(0, 2).Select(_ => Guid.NewGuid()).ToArray();
            foreach (var id in ids) await manager.EnqueueAsync(WellKnownQueueIds.MainQueueId, id);

            await manager.StartQueueAsync(WellKnownQueueIds.MainQueueId);
            await QueueTestSync.WaitUntilAsync(() => executor.Peak >= 2, "main queue items in flight");

            await manager.PauseQueueAsync(WellKnownQueueIds.MainQueueId);
            executor.Release();
            await QueueTestSync.WaitUntilAsync(() => executor.Active == 0, "workers quiesced");
            var paused = manager.GetQueue(WellKnownQueueIds.MainQueueId)!;
            Assert.Equal(QueueState.Paused, paused.State);
            Assert.All(paused.Items, item => Assert.Equal(QueueItemState.Paused, item.ItemState));

            await manager.ResumeQueueAsync(WellKnownQueueIds.MainQueueId);
            await QueueTestSync.WaitUntilAsync(
                () => manager.GetQueue(WellKnownQueueIds.MainQueueId)!.State == QueueState.Stopped,
                "main queue drained after resume", TimeSpan.FromSeconds(10));
            Assert.All(manager.GetQueue(WellKnownQueueIds.MainQueueId)!.Items,
                item => Assert.Equal(QueueItemState.Completed, item.ItemState));

            // The state transition is published before the atomic save completes.
            // Wait for the completed items to reach disk so the reload is a real
            // restart assertion rather than a race with the writer.
            await QueueTestSync.WaitUntilAsync(() =>
            {
                try
                {
                    return File.ReadAllText(Path.Combine(root, "state", "queues.json"))
                        .Contains("\"itemState\":3", StringComparison.Ordinal);
                }
                catch (IOException)
                {
                    return false;
                }
            }, "completed main-queue items persisted", TimeSpan.FromSeconds(30));
        }
        finally { await manager.DisposeAsync(); }

        // A fresh manager over the same repository must restore the built-in
        // Main Queue and its completed items, not a transient in-memory lane.
        var reloadedExecutor = new FakeQueueExecutor();
        var reloaded = new QueueManager(
            new JsonQueueRepository(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root })),
            reloadedExecutor);
        try
        {
            // Windows can briefly retain the atomic store handle after dispose;
            // retry the reload instead of making this a one-shot flake.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await reloaded.InitializeAsync();
                    break;
                }
                catch (IOException) when (attempt < 40)
                {
                    await Task.Delay(50);
                }
            }
            var main = reloaded.GetQueue(WellKnownQueueIds.MainQueueId);
            Assert.NotNull(main);
            Assert.Equal(WellKnownQueueIds.MainQueueName, main!.Name);
            Assert.True(main.IsBuiltIn);
            Assert.Equal(2, main.Items.Count);
            Assert.All(main.Items, item => Assert.Equal(QueueItemState.Completed, item.ItemState));
        }
        finally { await reloaded.DisposeAsync(); TryDelete(root); }
    }

    [Fact]
    public async Task ResumeWhilePausedWorkersAreUnwinding_StillDrainsTheQueue()
    {
        var executor = new PauseAwareExecutor();
        var (manager, root) = NewManager(executor);
        try
        {
            await manager.InitializeAsync();
            var ids = Enumerable.Range(0, 2).Select(_ => Guid.NewGuid()).ToArray();
            foreach (var id in ids)
                await manager.EnqueueAsync(WellKnownQueueIds.MainQueueId, id);

            await manager.StartQueueAsync(WellKnownQueueIds.MainQueueId);
            await QueueTestSync.WaitUntilAsync(() => executor.StartedCount >= 2,
                "both items started", TimeSpan.FromSeconds(10));

            await manager.PauseQueueAsync(WellKnownQueueIds.MainQueueId);
            // Both calls observe cancellation but stay inside ExecuteAsync, so the
            // manager still holds the old loop when resume runs.
            await executor.WaitForCanceledAsync(2);
            await manager.ResumeQueueAsync(WellKnownQueueIds.MainQueueId);
            executor.LetWorkersExit();

            await QueueTestSync.WaitUntilAsync(
                () => manager.GetQueue(WellKnownQueueIds.MainQueueId)!.State == QueueState.Stopped,
                "resumed queue drained", TimeSpan.FromSeconds(10));
            Assert.All(manager.GetQueue(WellKnownQueueIds.MainQueueId)!.Items,
                item => Assert.Equal(QueueItemState.Completed, item.ItemState));
            Assert.Equal(4, executor.StartedCount);
        }
        finally { await manager.DisposeAsync(); TryDelete(root); }
    }

    private sealed class PauseAwareExecutor : IQueueDownloadExecutor
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _canceled = new(0);
        private int _remainingBlocks = 2;
        private int _started;

        public int StartedCount => Volatile.Read(ref _started);

        public void LetWorkersExit() => _release.TrySetResult();

        public async Task WaitForCanceledAsync(int count)
        {
            for (var i = 0; i < count; i++)
                Assert.True(await _canceled.WaitAsync(TimeSpan.FromSeconds(10)),
                    "executor did not observe cancellation");
        }

        public async Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _started);
            if (Interlocked.Decrement(ref _remainingBlocks) >= 0)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _canceled.Release();
                    // Hold the worker inside ExecuteAsync until the test has resumed
                    // the queue, so the old loop is still registered at resume time.
                    await _release.Task.ConfigureAwait(false);
                    throw;
                }
            }
            return new DownloadExecutionResult(DownloadLifecycleState.Completed, downloadId + ".bin", 1);
        }
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, true); } catch { }
    }
}
