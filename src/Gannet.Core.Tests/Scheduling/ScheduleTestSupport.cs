using System.Collections.Concurrent;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;

namespace Gannet.Core.Tests.Scheduling;

internal sealed class RecordingQueueManager : IQueueManager
{
    public readonly ConcurrentQueue<Guid> Started = new();
    public readonly ConcurrentQueue<Guid> Stopped = new();
    public readonly ConcurrentQueue<(Guid QueueId, Guid DownloadId)> Enqueued = new();
    public readonly ConcurrentDictionary<Guid, QueueState> States = new();

    public event EventHandler<QueueStateChangedEventArgs>? QueueStateChanged;
    public event EventHandler<QueueCompletedEventArgs>? QueueCompleted;

    public Task InitializeAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task<DownloadQueueDefinition> CreateQueueAsync(string name, QueuePolicy? policy = null, CancellationToken ct = default)
        => throw new NotSupportedException();
    public Task RenameQueueAsync(Guid queueId, string newName, CancellationToken ct = default) => throw new NotSupportedException();
    public Task UpdatePolicyAsync(Guid queueId, QueuePolicy newPolicy, CancellationToken ct = default) => throw new NotSupportedException();
    public Task DeleteQueueAsync(Guid queueId, CancellationToken ct = default) => throw new NotSupportedException();
    public IReadOnlyList<DownloadQueueDefinition> GetQueues() => Array.Empty<DownloadQueueDefinition>();
    public DownloadQueueDefinition? GetQueue(Guid queueId) => null;
    public Task EnqueueAsync(Guid queueId, Guid downloadId, QueueItemPriority priority = QueueItemPriority.Normal, CancellationToken ct = default)
    {
        Enqueued.Enqueue((queueId, downloadId));
        return Task.CompletedTask;
    }
    public Task RemoveItemAsync(Guid queueId, Guid downloadId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task MoveItemAsync(Guid queueId, Guid downloadId, int targetIndex, CancellationToken ct = default) => throw new NotSupportedException();
    public Task MoveItemUpAsync(Guid queueId, Guid downloadId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task MoveItemDownAsync(Guid queueId, Guid downloadId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task MoveToTopAsync(Guid queueId, Guid downloadId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task MoveToBottomAsync(Guid queueId, Guid downloadId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task SetItemPriorityAsync(Guid queueId, Guid downloadId, QueueItemPriority priority, CancellationToken ct = default) => throw new NotSupportedException();

    public Task StartQueueAsync(Guid queueId, CancellationToken ct = default)
    {
        Started.Enqueue(queueId);
        var previous = States.TryGetValue(queueId, out var s) ? s : QueueState.Stopped;
        States[queueId] = QueueState.Running;
        QueueStateChanged?.Invoke(this, new QueueStateChangedEventArgs(queueId, previous, QueueState.Running, "Schedule"));
        return Task.CompletedTask;
    }
    public Task PauseQueueAsync(Guid queueId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task ResumeQueueAsync(Guid queueId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task StopQueueAsync(Guid queueId, CancellationToken ct = default)
    {
        Stopped.Enqueue(queueId);
        var previous = States.TryGetValue(queueId, out var s) ? s : QueueState.Running;
        States[queueId] = QueueState.Stopped;
        QueueStateChanged?.Invoke(this, new QueueStateChangedEventArgs(queueId, previous, QueueState.Stopped, "Schedule"));
        return Task.CompletedTask;
    }
    public Task StopAllQueuesAsync(TimeSpan gracefulTimeout, CancellationToken ct = default) => throw new NotSupportedException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Complete(Guid queueId, PostQueueActionKind action = PostQueueActionKind.None, int completed = 1, int failed = 0)
        => QueueCompleted?.Invoke(this, new QueueCompletedEventArgs(queueId, completed, failed, action, false, TimeSpan.Zero));
}

internal sealed class FakeSystemPowerExecutor : ISystemPowerExecutor
{
    private int _calls;
    public readonly ConcurrentQueue<PostQueueActionKind> Actions = new();
    public int Calls => Volatile.Read(ref _calls);

    public Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason, Guid requestId, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _calls);
        Actions.Enqueue(action);
        return Task.FromResult(new PowerActionResult(requestId, action, true, null, DateTimeOffset.UtcNow));
    }
}

internal static class ScheduleTestSupport
{
    public static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp42-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    public static ScheduleDefinition Recurring(Guid queueId, string name = "Nightly", ScheduleDays days = ScheduleDays.EveryDay,
        TimeOnly? start = null, TimeOnly? stop = null, MissedRunPolicy missed = MissedRunPolicy.NotifyOnly)
        => new(Guid.NewGuid(), name, ScheduleKind.Recurring, queueId, true,
            start ?? new TimeOnly(2, 0), stop, days, missed);

    public static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (cts.IsCancellationRequested) throw new TimeoutException("Timed out: " + because);
            await Task.Delay(10, CancellationToken.None).ConfigureAwait(false);
        }
    }
}
