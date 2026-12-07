using System.Collections.Concurrent;
using Gannet.Core.Engine;
using Gannet.Core.Queues;

namespace Gannet.Core.Tests.Queues;

/// <summary>
/// Deterministic queue executor for WP-4.1 tests. Optionally blocks every item
/// on a shared gate so concurrency peaks can be observed, and records the exact
/// start order for priority/reorder assertions.
/// </summary>
internal sealed class FakeQueueExecutor : IQueueDownloadExecutor
{
    private readonly Func<Guid, DownloadExecutionResult>? _resultFactory;
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<Guid> _started = new();
    private readonly bool _block;
    private int _active;
    private int _peak;

    public FakeQueueExecutor(Func<Guid, DownloadExecutionResult>? resultFactory = null, bool block = false)
    {
        _resultFactory = resultFactory;
        _block = block;
    }

    public static DownloadExecutionResult Done(Guid id)
        => new(DownloadLifecycleState.Completed, id + ".bin", 1);

    public int Peak => Volatile.Read(ref _peak);
    public Guid[] Started => _started.ToArray();
    public int StartedCount => _started.Count;
    public int Active => Volatile.Read(ref _active);

    public void Release() => _gate.TrySetResult();

    public async Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default)
    {
        _started.Enqueue(downloadId);
        var now = Interlocked.Increment(ref _active);
        int observed;
        while ((observed = Volatile.Read(ref _peak)) < now)
            Interlocked.CompareExchange(ref _peak, now, observed);
        try
        {
            if (_block) await _gate.Task.WaitAsync(ct).ConfigureAwait(false);
            return _resultFactory?.Invoke(downloadId) ?? Done(downloadId);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}

internal static class QueueTestSync
{
    public static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan? timeout = null)
    {
        // These waits assert progress, not latency (the performance budget tests
        // cover latency). A contended CI runner can delay worker start or state
        // persistence by many seconds, so a genuine hang still fails at 30 s but a
        // correct run cannot flap on scheduling.
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(30));
        while (!condition())
        {
            if (cts.IsCancellationRequested)
                throw new TimeoutException("Timed out waiting for: " + because);
            await Task.Delay(10, CancellationToken.None).ConfigureAwait(false);
        }
    }
}
