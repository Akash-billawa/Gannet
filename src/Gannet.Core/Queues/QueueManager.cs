using System.Collections.Concurrent;
using Gannet.Core.Engine;
using Gannet.Core.Networking;

namespace Gannet.Core.Queues;

/// <summary>
/// WP-4.1 queue manager: deterministic ordering, per-queue concurrency backed by
/// a single global slot governor, live bandwidth cap coordination, disk/quota
/// circuit breakers and safe post-queue action emission.
/// </summary>
public sealed class QueueManager : IQueueManager
{
    private const string DiskFullReason = "DiskFull";
    private const string QuotaReason = "QuotaReached";
    private const string DiskFullErrorCode = "ERR_DISK_FULL";
    private const string QuotaErrorCode = "ERR_QUOTA_EXCEEDED";

    private readonly IQueueRepository _repository;
    private readonly IQueueDownloadExecutor _executor;
    private readonly GlobalConcurrencyGovernor _governor;
    private readonly HierarchicalBandwidthLimiter _bandwidth;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, DownloadQueueDefinition> _queues = new();
    private readonly Dictionary<Guid, QueueLoop> _loops = new();
    private readonly ConcurrentDictionary<Guid, byte> _activeItems = new();
    private readonly HashSet<Guid> _completionFired = new();
    private bool _initialized;

    public QueueManager(IQueueRepository repository, IQueueDownloadExecutor executor,
        GlobalConcurrencyGovernor? governor = null, HierarchicalBandwidthLimiter? bandwidth = null)
    {
        _repository = repository;
        _executor = executor;
        _governor = governor ?? new GlobalConcurrencyGovernor();
        _bandwidth = bandwidth ?? new HierarchicalBandwidthLimiter();
    }

    public event EventHandler<QueueStateChangedEventArgs>? QueueStateChanged;
    public event EventHandler<QueueCompletedEventArgs>? QueueCompleted;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var snapshot = await _repository.LoadAndNormalizeAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            _queues.Clear();
            foreach (var q in snapshot.Queues) _queues[q.Id] = q;
            foreach (var q in _queues.Values) SyncBandwidthLocked(q);
            _initialized = true;
        }
    }

    public IReadOnlyList<DownloadQueueDefinition> GetQueues()
    {
        lock (_gate) return _queues.Values
            .OrderBy(q => q.Id == WellKnownQueueIds.MainQueueId ? 0 : 1)
            .ThenBy(q => q.Name, StringComparer.OrdinalIgnoreCase)
            .Select(Clone).ToArray();
    }

    public DownloadQueueDefinition? GetQueue(Guid queueId)
    {
        lock (_gate) return _queues.TryGetValue(queueId, out var q) ? Clone(q) : null;
    }

    public async Task<DownloadQueueDefinition> CreateQueueAsync(string name, QueuePolicy? policy = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        DownloadQueueDefinition created;
        lock (_gate)
        {
            EnsureInit();
            created = new DownloadQueueDefinition(Guid.NewGuid(), name, false, QueueState.Stopped,
                (policy ?? new QueuePolicy()).Clamp(), Array.Empty<QueueItemEntry>());
            _queues[created.Id] = created;
            SyncBandwidthLocked(created);
        }
        await PersistAsync(ct).ConfigureAwait(false);
        return Clone(created);
    }

    public async Task RenameQueueAsync(Guid queueId, string newName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        lock (_gate)
        {
            EnsureInit();
            _queues[queueId] = GetRequiredLocked(queueId) with { Name = newName };
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdatePolicyAsync(Guid queueId, QueuePolicy newPolicy, CancellationToken ct = default)
    {
        QueuePolicy clamped;
        lock (_gate)
        {
            EnsureInit();
            clamped = newPolicy.Clamp();
            _queues[queueId] = GetRequiredLocked(queueId) with { Policy = clamped };
            SyncBandwidthLocked(_queues[queueId]);
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteQueueAsync(Guid queueId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            EnsureInit();
            if (queueId == WellKnownQueueIds.MainQueueId)
                throw new InvalidOperationException("The Main Queue cannot be deleted.");
            var queue = GetRequiredLocked(queueId);
            StopLoopLocked(queueId);
            var main = _queues[WellKnownQueueIds.MainQueueId];
            var relocated = main.Items.Concat(queue.Items
                    .Where(i => i.ItemState is QueueItemState.Pending or QueueItemState.Paused or QueueItemState.Active)
                    .Select(i => i with { ItemState = QueueItemState.Pending }))
                .Select((item, index) => item with { OrderIndex = index }).ToArray();
            _queues[WellKnownQueueIds.MainQueueId] = main with { Items = relocated };
            _queues.Remove(queueId);
            _completionFired.Remove(queueId);
            _bandwidth.GetOrCreateQueueLimiter(queueId).SetLimitBytesPerSecond(null);
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task EnqueueAsync(Guid queueId, Guid downloadId, QueueItemPriority priority = QueueItemPriority.Normal, CancellationToken ct = default)
    {
        lock (_gate)
        {
            EnsureInit();
            var queue = GetRequiredLocked(queueId);
            if (_queues.Values.Any(q => q.Items.Any(i => i.DownloadId == downloadId)))
                throw new InvalidOperationException("This download already belongs to a queue.");
            var item = new QueueItemEntry(downloadId, queue.Items.Count, priority, QueueItemState.Pending, DateTimeOffset.UtcNow);
            _queues[queueId] = queue with { Items = queue.Items.Append(item).ToArray() };
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public Task RemoveItemAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => ReindexAsync(queueId, q => q.Items.Where(i => i.DownloadId != downloadId).ToArray(), ct);

    public Task MoveItemAsync(Guid queueId, Guid downloadId, int targetIndex, CancellationToken ct = default)
        => ReindexAsync(queueId, q =>
        {
            var items = q.Items.OrderBy(i => i.OrderIndex).ToList();
            var source = items.FindIndex(i => i.DownloadId == downloadId);
            if (source < 0) return q.Items;
            var item = items[source];
            items.RemoveAt(source);
            items.Insert(Math.Clamp(targetIndex, 0, items.Count), item);
            return items.Select((x, i) => x with { OrderIndex = i }).ToArray();
        }, ct);

    public Task MoveItemUpAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => MoveRelativeAsync(queueId, downloadId, -1, ct);

    public Task MoveItemDownAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => MoveRelativeAsync(queueId, downloadId, 1, ct);

    public Task MoveToTopAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => MoveItemAsync(queueId, downloadId, 0, ct);

    public Task MoveToBottomAsync(Guid queueId, Guid downloadId, CancellationToken ct = default)
        => MoveItemAsync(queueId, downloadId, int.MaxValue, ct);

    public Task SetItemPriorityAsync(Guid queueId, Guid downloadId, QueueItemPriority priority, CancellationToken ct = default)
        => ReindexAsync(queueId, q => q.Items.Select(i => i.DownloadId == downloadId ? i with { Priority = priority } : i).ToArray(), ct);

    public Task StartQueueAsync(Guid queueId, CancellationToken ct = default)
        => SetStateAsync(queueId, QueueState.Running, null, ct);

    public Task PauseQueueAsync(Guid queueId, CancellationToken ct = default)
        => SetStateAsync(queueId, QueueState.Paused, "Manual", ct);

    public Task ResumeQueueAsync(Guid queueId, CancellationToken ct = default)
        => SetStateAsync(queueId, QueueState.Running, null, ct);

    public Task StopQueueAsync(Guid queueId, CancellationToken ct = default)
        => SetStateAsync(queueId, QueueState.Stopped, "Manual", ct);

    public async Task StopAllQueuesAsync(TimeSpan gracefulTimeout, CancellationToken ct = default)
    {
        List<Guid> ids;
        lock (_gate) { ids = _queues.Keys.ToList(); }
        foreach (var id in ids) await SetStateAsync(id, QueueState.Stopped, "Manual", ct).ConfigureAwait(false);

        using var timeout = new CancellationTokenSource(gracefulTimeout);
        while (_activeItems.Count > 0 && !timeout.IsCancellationRequested)
            await Task.Delay(25, CancellationToken.None).ConfigureAwait(false);

        lock (_gate)
        {
            foreach (var q in _queues.Values.ToList())
            {
                var items = q.Items.Select(i => i.ItemState == QueueItemState.Active
                    ? i with { ItemState = QueueItemState.Paused } : i).ToArray();
                _queues[q.Id] = q with { Items = items };
            }
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            foreach (var loop in _loops.Values) loop.Cts.Cancel();
            _loops.Clear();
        }
        return ValueTask.CompletedTask;
    }

    private async Task SetStateAsync(Guid queueId, QueueState state, string? reason, CancellationToken ct)
    {
        QueueState previous;
        int workerCount = 0;
        lock (_gate)
        {
            EnsureInit();
            var queue = GetRequiredLocked(queueId);
            previous = queue.State;
            if (state == QueueState.Running && previous == QueueState.Running) return;

            if (state != QueueState.Running)
            {
                StopLoopLocked(queueId);
                var items = queue.Items.Select(i => i.ItemState == QueueItemState.Active
                    ? i with { ItemState = QueueItemState.Paused } : i).ToArray();
                queue = queue with { Items = items };
            }
            else
            {
                _completionFired.Remove(queueId);
            }

            _queues[queueId] = queue with
            {
                State = state,
                PauseReason = state == QueueState.Paused ? reason : null,
                EffectivePostAction = PostQueueActionKind.None,
                PostActionSuppressedReason = null
            };

            if (state == QueueState.Running)
            {
                workerCount = Math.Clamp(queue.Policy.MaxConcurrentDownloads, 1,
                    Security.ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads);
                StartLoopLocked(queueId, workerCount);
            }
        }
        QueueStateChanged?.Invoke(this, new QueueStateChangedEventArgs(queueId, previous, state, reason));
        await PersistAsync(ct).ConfigureAwait(false);
    }

    private void StartLoopLocked(Guid queueId, int workerCount)
    {
        if (_loops.ContainsKey(queueId)) return;
        var loop = new QueueLoop(new CancellationTokenSource(), workerCount);
        _loops[queueId] = loop;
        var token = loop.Cts.Token;
        for (var i = 0; i < workerCount; i++)
            _ = Task.Run(() => RunWorkerAsync(queueId, token));
    }

    private void StopLoopLocked(Guid queueId)
    {
        if (_loops.Remove(queueId, out var loop)) loop.Cts.Cancel();
    }

    private async Task RunWorkerAsync(Guid queueId, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Guid downloadId;
                QueuePolicy policy;
                lock (_gate)
                {
                    if (!_queues.TryGetValue(queueId, out var q) || q.State != QueueState.Running) break;
                    var next = NextEligibleLocked(q);
                    if (next is null) break;
                    downloadId = next.DownloadId;
                    policy = q.Policy;
                    _queues[queueId] = q with
                    {
                        Items = q.Items.Select(i => i.DownloadId == downloadId
                            ? i with { ItemState = QueueItemState.Active } : i).ToArray()
                    };
                }

                IAsyncDisposable? lease = null;
                try
                {
                    lease = await _governor.AcquireSlotAsync(ct).ConfigureAwait(false);
                    _activeItems[downloadId] = 1;
                    DownloadExecutionResult result;
                    try
                    {
                        result = await _executor.ExecuteAsync(downloadId, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        result = new DownloadExecutionResult(DownloadLifecycleState.Failed, null, 0,
                            "ERR_UNKNOWN", ex.Message);
                    }
                    await HandleResultAsync(queueId, downloadId, result, policy, ct).ConfigureAwait(false);
                }
                finally
                {
                    _activeItems.TryRemove(downloadId, out _);
                    if (lease is not null) await lease.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            await WorkerExitedAsync(queueId, ct).ConfigureAwait(false);
        }
    }

    private async Task WorkerExitedAsync(Guid queueId, CancellationToken ct)
    {
        var fireCompletion = false;
        lock (_gate)
        {
            if (!_loops.TryGetValue(queueId, out var loop)) return;
            if (Interlocked.Decrement(ref loop.RemainingWorkers) > 0) return;
            _loops.Remove(queueId);

            if (!_queues.TryGetValue(queueId, out var queue)) return;

            if (ct.IsCancellationRequested)
            {
                // A pause or stop cancelled this worker set. If the queue was
                // resumed (or started) while the workers were still unwinding,
                // SetStateAsync saw this loop and started nothing. Start a fresh
                // set now so a resumed queue can never be stranded.
                if (queue.State == QueueState.Running)
                {
                    var workerCount = Math.Clamp(queue.Policy.MaxConcurrentDownloads, 1,
                        Security.ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads);
                    StartLoopLocked(queueId, workerCount);
                }
                return;
            }

            fireCompletion = true;
        }
        if (fireCompletion) await CompleteIfDrainedAsync(queueId).ConfigureAwait(false);
    }

    private async Task HandleResultAsync(Guid queueId, Guid downloadId, DownloadExecutionResult result,
        QueuePolicy policy, CancellationToken ct)
    {
        var pauseAll = result.ErrorCode == DiskFullErrorCode ? DiskFullReason
            : IsQuotaSignal(result) ? QuotaReason : null;

        lock (_gate)
        {
            if (!_queues.TryGetValue(queueId, out var q) || q.State != QueueState.Running) return;

            var item = q.Items.First(i => i.DownloadId == downloadId);
            var newState = result.State switch
            {
                DownloadLifecycleState.Completed => QueueItemState.Completed,
                DownloadLifecycleState.Paused => QueueItemState.Paused,
                DownloadLifecycleState.Canceled => QueueItemState.Canceled,
                _ => QueueItemState.Failed
            };
            var updated = item with
            {
                ItemState = newState,
                LastErrorCode = result.ErrorCode,
                RetryCount = item.RetryCount + (newState == QueueItemState.Failed ? 1 : 0)
            };
            var items = q.Items.Select(i => i.DownloadId == downloadId ? updated : i).ToArray();

            if (pauseAll is not null)
            {
                StopLoopLocked(queueId);
                items = items.Select(i => i.ItemState == QueueItemState.Active && i.DownloadId != downloadId
                        ? i with { ItemState = QueueItemState.Paused } : i).ToArray();
                _queues[queueId] = q with { Items = items, State = QueueState.Paused, PauseReason = pauseAll };
                QueueStateChanged?.Invoke(this, new QueueStateChangedEventArgs(queueId, QueueState.Running, QueueState.Paused, pauseAll));
            }
            else if (newState == QueueItemState.Failed && policy.FailurePolicy == QueueFailurePolicy.StopQueueOnFailure)
            {
                StopLoopLocked(queueId);
                items = items.Select(i => i.DownloadId != downloadId &&
                        i.ItemState is QueueItemState.Pending or QueueItemState.Active
                        ? i with { ItemState = QueueItemState.Canceled } : i).ToArray();
                _queues[queueId] = q with { Items = items, State = QueueState.Stopped, PauseReason = null };
                QueueStateChanged?.Invoke(this, new QueueStateChangedEventArgs(queueId, QueueState.Running, QueueState.Stopped, "ItemFailed"));
                return;
            }
            else
            {
                _queues[queueId] = q with { Items = items };
            }
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    private async Task CompleteIfDrainedAsync(Guid queueId)
    {
        QueueCompletedEventArgs? completed = null;
        lock (_gate)
        {
            if (!_queues.TryGetValue(queueId, out var queue) || queue.State != QueueState.Running) return;
            if (_completionFired.Contains(queueId)) return;
            if (queue.Items.Any(i => i.ItemState is QueueItemState.Pending or QueueItemState.Active)) return;
            _completionFired.Add(queueId);

            var completedCount = queue.Items.Count(i => i.ItemState == QueueItemState.Completed);
            var failedCount = queue.Items.Count(i => i.ItemState == QueueItemState.Failed);
            var policy = queue.Policy;
            var suppress = policy.TriggerPostActionOnlyIfAllSucceeded && failedCount > 0;
            var effective = suppress ? PostQueueActionKind.None : policy.PostQueueAction;
            var isPower = effective is PostQueueActionKind.SleepSystem
                or PostQueueActionKind.HibernateSystem or PostQueueActionKind.ShutdownSystem;

            queue = queue with
            {
                State = QueueState.Stopped,
                EffectivePostAction = effective,
                PostActionSuppressedReason = suppress ? "OneOrMoreDownloadsFailed" : null,
                RequiresCancellableCountdown = isPower,
                CountdownDuration = isPower ? TimeSpan.FromSeconds(60) : TimeSpan.Zero
            };
            _queues[queueId] = queue;
            completed = new QueueCompletedEventArgs(queueId, completedCount, failedCount, effective,
                isPower, isPower ? TimeSpan.FromSeconds(60) : TimeSpan.Zero);
        }
        if (completed is not null) QueueCompleted?.Invoke(this, completed);
        await PersistAsync().ConfigureAwait(false);
    }

    private static bool IsQuotaSignal(DownloadExecutionResult result)
        => result.PauseReason is QuotaReason or "Quota"
           || result.ErrorCode == QuotaErrorCode;

    private static QueueItemEntry? NextEligibleLocked(DownloadQueueDefinition q)
        => q.Items.Where(i => i.ItemState is QueueItemState.Paused or QueueItemState.Pending)
            .OrderByDescending(i => i.Priority)
            .ThenBy(i => i.OrderIndex)
            .ThenBy(i => i.AddedUtc)
            .FirstOrDefault();

    private Task ReindexAsync(Guid queueId, Func<DownloadQueueDefinition, IReadOnlyList<QueueItemEntry>> transform, CancellationToken ct)
    {
        lock (_gate)
        {
            EnsureInit();
            var q = GetRequiredLocked(queueId);
            _queues[queueId] = q with { Items = transform(q).Select((x, i) => x with { OrderIndex = i }).ToArray() };
        }
        return PersistAsync(ct);
    }

    private Task MoveRelativeAsync(Guid queueId, Guid downloadId, int delta, CancellationToken ct)
    {
        lock (_gate)
        {
            EnsureInit();
            var q = GetRequiredLocked(queueId);
            var items = q.Items.OrderBy(i => i.OrderIndex).ToList();
            var idx = items.FindIndex(i => i.DownloadId == downloadId);
            if (idx < 0) return Task.CompletedTask;
            var target = Math.Clamp(idx + delta, 0, items.Count - 1);
            var item = items[idx];
            items.RemoveAt(idx);
            items.Insert(target, item);
            _queues[queueId] = q with { Items = items.Select((x, i) => x with { OrderIndex = i }).ToArray() };
        }
        return PersistAsync(ct);
    }

    private void SyncBandwidthLocked(DownloadQueueDefinition queue)
        => _bandwidth.GetOrCreateQueueLimiter(queue.Id)
            .SetLimitBytesPerSecond(queue.Policy.MaxBandwidthBytesPerSecond);

    private Task PersistAsync(CancellationToken ct = default)
    {
        lock (_gate) return _repository.SaveAsync(new QueueStoreSnapshot(_queues.Values.ToArray(), 1), ct);
    }

    private void EnsureInit()
    {
        if (!_initialized) throw new InvalidOperationException("QueueManager.InitializeAsync must be called first.");
    }

    private DownloadQueueDefinition GetRequiredLocked(Guid queueId)
        => _queues.TryGetValue(queueId, out var q) ? q : throw new KeyNotFoundException($"Queue {queueId} not found.");

    private static DownloadQueueDefinition Clone(DownloadQueueDefinition q) => q with { Items = q.Items.ToArray() };

    private sealed class QueueLoop
    {
        public QueueLoop(CancellationTokenSource cts, int workerCount)
        {
            Cts = cts;
            RemainingWorkers = workerCount;
        }

        public CancellationTokenSource Cts { get; }
        public int RemainingWorkers;
    }
}
