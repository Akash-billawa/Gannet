using Gannet.Core.Queues;

namespace Gannet.Core.Schedules;

/// <summary>WP-4.2 orchestrator: deterministic schedule evaluation, periodic sync,
/// missed-run detection across restarts/sleep, and safe post-queue power handoff.</summary>
public sealed class ScheduleEngine : IScheduleEngine
{
    private static readonly TimeSpan MissedRunGap = TimeSpan.FromMinutes(2);

    private readonly IScheduleRepository _repository;
    private readonly IQueueManager _queues;
    private readonly IPeriodicSyncExecutor _sync;
    private readonly PowerActionGuard? _powerGuard;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _tz;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _activeWindows = new();
    private ScheduleStoreSnapshot _state = new(Array.Empty<ScheduleDefinition>(), null,
        Array.Empty<MissedRunNotice>(), 1);
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private bool _initialized;

    public ScheduleEngine(IScheduleRepository repository, IQueueManager queues,
        IPeriodicSyncExecutor? sync = null, TimeProvider? timeProvider = null,
        TimeZoneInfo? timeZone = null, PowerActionGuard? powerGuard = null)
    {
        _repository = repository;
        _queues = queues;
        _sync = sync ?? new HttpPeriodicSyncExecutor();
        _powerGuard = powerGuard;
        _time = timeProvider ?? TimeProvider.System;
        _tz = timeZone ?? TimeZoneInfo.Utc;
    }

    public event EventHandler<MissedRunNotice>? MissedRunDetected;
    public event EventHandler<ScheduleDefinition>? ScheduleTriggered;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        _state = await _repository.LoadAsync(ct).ConfigureAwait(false);
        _powerGuard?.AttachToQueueManager(_queues);
        _initialized = true;

        var now = _time.GetUtcNow();
        if (_state.LastEvaluatedUtc is { } last && now - last > MissedRunGap)
            await DetectMissedRunsAsync(last, now, ct).ConfigureAwait(false);

        _state = _state with { LastEvaluatedUtc = now };
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task<ScheduleDefinition> CreateScheduleAsync(ScheduleDefinition schedule, CancellationToken ct = default)
    {
        EnsureInit();
        var created = (schedule.Id == Guid.Empty ? schedule with { Id = Guid.NewGuid() } : schedule).Clamp();
        lock (_gate) _state = _state with { Schedules = _state.Schedules.Append(created).ToArray() };
        await PersistAsync(ct).ConfigureAwait(false);
        return created;
    }

    public async Task UpdateScheduleAsync(ScheduleDefinition schedule, CancellationToken ct = default)
    {
        EnsureInit();
        var clamped = schedule.Clamp();
        lock (_gate) ReplaceScheduleLocked(clamped);
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task SetScheduleEnabledAsync(Guid scheduleId, bool enabled, CancellationToken ct = default)
    {
        EnsureInit();
        lock (_gate)
        {
            var current = GetRequiredLocked(scheduleId);
            ReplaceScheduleLocked(current with { Enabled = enabled });
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteScheduleAsync(Guid scheduleId, CancellationToken ct = default)
    {
        EnsureInit();
        lock (_gate)
        {
            _state = _state with
            {
                Schedules = _state.Schedules.Where(s => s.Id != scheduleId).ToArray(),
                PendingMissedRunNotices = _state.PendingMissedRunNotices.Where(n => n.ScheduleId != scheduleId).ToArray()
            };
            _activeWindows.Remove(scheduleId);
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public IReadOnlyList<ScheduleDefinition> GetSchedules()
    {
        lock (_gate) return _state.Schedules.ToArray();
    }

    public NextRunPreview? GetNextRunPreview(Guid scheduleId)
    {
        lock (_gate)
        {
            var schedule = _state.Schedules.FirstOrDefault(s => s.Id == scheduleId);
            return schedule is null ? null : NextRunCalculator.ComputeNextRun(schedule, _time.GetUtcNow(), _tz);
        }
    }

    public IReadOnlyList<MissedRunNotice> GetPendingMissedRunNotices()
    {
        lock (_gate) return _state.PendingMissedRunNotices.Where(n => !n.Acknowledged).ToArray();
    }

    public async Task AcknowledgeMissedRunAsync(Guid noticeId, bool runNow = false, CancellationToken ct = default)
    {
        EnsureInit();
        ScheduleDefinition? schedule = null;
        lock (_gate)
        {
            var notice = _state.PendingMissedRunNotices.FirstOrDefault(n => n.Id == noticeId);
            if (notice is null) return;
            schedule = _state.Schedules.FirstOrDefault(s => s.Id == notice.ScheduleId);
            _state = _state with
            {
                PendingMissedRunNotices = _state.PendingMissedRunNotices.Where(n => n.Id != noticeId).ToArray()
            };
        }
        if (runNow && schedule is { Enabled: true }) await _queues.StartQueueAsync(schedule.QueueId, ct).ConfigureAwait(false);
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task EvaluateNowAsync(CancellationToken ct = default)
    {
        EnsureInit();
        var now = _time.GetUtcNow();
        var last = _state.LastEvaluatedUtc;
        if (last is null)
        {
            _state = _state with { LastEvaluatedUtc = now };
            await PersistAsync(ct).ConfigureAwait(false);
            return;
        }

        if (now - last > MissedRunGap) await DetectMissedRunsAsync(last.Value, now, ct).ConfigureAwait(false);
        await EvaluateActiveWindowsAsync(now, ct).ConfigureAwait(false);

        _state = _state with { LastEvaluatedUtc = now };
        await PersistAsync(ct).ConfigureAwait(false);
    }

    public async Task NotifySystemResumedAsync(CancellationToken ct = default)
    {
        _powerGuard?.CancelCountdown("SystemResumed");
        await EvaluateNowAsync(ct).ConfigureAwait(false);
    }

    public Task StartLoopAsync(CancellationToken ct = default)
    {
        EnsureInit();
        if (_loopTask is not null) return Task.CompletedTask;
        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _loopCts.Token;
        _loopTask = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await EvaluateNowAsync(token).ConfigureAwait(false);
                    await Task.Delay(1000, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
        });
        return Task.CompletedTask;
    }

    public async Task StopLoopAsync(CancellationToken ct = default)
    {
        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _loopTask = null;
        _loopCts?.Dispose();
        _loopCts = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopLoopAsync().ConfigureAwait(false);
        if (_powerGuard is not null) await _powerGuard.DisposeAsync().ConfigureAwait(false);
    }

    private async Task DetectMissedRunsAsync(DateTimeOffset last, DateTimeOffset now, CancellationToken ct)
    {
        var notices = new List<MissedRunNotice>();
        var starts = new List<Guid>();
        lock (_gate)
        {
            foreach (var schedule in _state.Schedules.Where(s => s.Enabled).ToArray())
            {
                var missed = NextRunCalculator.FindMissedRuns(schedule, last, now, _tz);
                if (missed.Count == 0) continue;

                var mostRecent = missed[^1];
                notices.Add(new MissedRunNotice(Guid.NewGuid(), schedule.Id,
                    $"Missed {missed.Count} scheduled run{(missed.Count == 1 ? "" : "s")} for \"{schedule.Name}\" " +
                    $"(most recent: {TimeZoneInfo.ConvertTime(mostRecent, _tz):g}).",
                    missed.Count, mostRecent));
                ReplaceScheduleLocked(schedule with { LastTriggeredSlotUtc = mostRecent });

                if (schedule.MissedPolicy == MissedRunPolicy.NotifyOnly) continue;
                var missedStop = NextRunCalculator.ComputeStopForSlot(schedule, mostRecent, _tz);
                var within = schedule.MissedPolicy == MissedRunPolicy.StartImmediately
                    || missedStop is null || now < missedStop.Value;
                if (within) starts.Add(schedule.QueueId);
            }

            if (notices.Count > 0)
            {
                _state = _state with
                {
                    PendingMissedRunNotices = _state.PendingMissedRunNotices
                        .Concat(notices).Take(ScheduleStoreSnapshot.MaxPendingNotices).ToArray()
                };
            }
        }

        foreach (var notice in notices) MissedRunDetected?.Invoke(this, notice);
        foreach (var queueId in starts) await _queues.StartQueueAsync(queueId, ct).ConfigureAwait(false);
        await PersistAsync(ct).ConfigureAwait(false);
    }

    private async Task EvaluateActiveWindowsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var starts = new List<(ScheduleDefinition Schedule, Guid QueueId)>();
        var stops = new List<Guid>();
        var syncs = new List<ScheduleDefinition>();

        lock (_gate)
        {
            foreach (var schedule in _state.Schedules.Where(s => s.Enabled).ToArray())
            {
                if (schedule.Kind == ScheduleKind.OneTime)
                {
                    if (schedule.OneTimeAtUtc is { } at && at <= now
                        && (!schedule.LastTriggeredSlotUtc.HasValue || at > schedule.LastTriggeredSlotUtc.Value))
                    {
                        starts.Add((schedule, schedule.QueueId));
                        ReplaceScheduleLocked(schedule with { Enabled = false, LastTriggeredSlotUtc = at });
                    }
                    continue;
                }

                if (schedule.Kind == ScheduleKind.PeriodicSync)
                {
                    var interval = schedule.SyncInterval ?? TimeSpan.FromMinutes(ScheduleDefinition.MinimumSyncIntervalMinutes);
                    var dueAt = (schedule.LastTriggeredSlotUtc ?? now) + interval;
                    if (now >= dueAt)
                    {
                        syncs.Add(schedule);
                        ReplaceScheduleLocked(schedule with { LastTriggeredSlotUtc = now });
                    }
                    continue;
                }

                var preview = NextRunCalculator.ComputeNextRun(schedule, now, _tz);
                if (preview.IsCurrentlyInsideWindow && preview.NextStartUtc is { } slot
                    && (!schedule.LastTriggeredSlotUtc.HasValue || slot > schedule.LastTriggeredSlotUtc.Value))
                {
                    starts.Add((schedule, schedule.QueueId));
                    ReplaceScheduleLocked(schedule with { LastTriggeredSlotUtc = slot });
                    _activeWindows.Add(schedule.Id);
                }
                else if (!preview.IsCurrentlyInsideWindow && _activeWindows.Contains(schedule.Id))
                {
                    stops.Add(schedule.QueueId);
                    _activeWindows.Remove(schedule.Id);
                }
            }
        }

        foreach (var (schedule, queueId) in starts)
        {
            await _queues.StartQueueAsync(queueId, ct).ConfigureAwait(false);
            ScheduleTriggered?.Invoke(this, schedule);
        }
        foreach (var queueId in stops)
            await _queues.StopQueueAsync(queueId, ct).ConfigureAwait(false);

        foreach (var schedule in syncs)
        {
            var target = new PeriodicSyncTarget(schedule.Id, schedule.TargetUrl ?? string.Empty,
                schedule.QueueId, schedule.SyncInterval ?? TimeSpan.FromMinutes(5));
            var result = await _sync.CheckAsync(target, schedule, ct).ConfigureAwait(false);
            if (result.Outcome == SyncOutcome.UpdateDetected)
                await _queues.EnqueueAsync(schedule.QueueId, Guid.NewGuid(), ct: ct).ConfigureAwait(false);
            lock (_gate)
            {
                var current = GetRequiredLocked(schedule.Id);
                ReplaceScheduleLocked(current with
                {
                    LastETag = result.ETag ?? current.LastETag,
                    LastModified = result.LastModified ?? current.LastModified,
                    LastContentLength = result.ContentLength ?? current.LastContentLength,
                    ConsecutiveFailures = result.Outcome == SyncOutcome.Failed ? current.ConsecutiveFailures + 1 : 0
                });
            }
        }
        await PersistAsync(ct).ConfigureAwait(false);
    }

    private Task PersistAsync(CancellationToken ct)
    {
        ScheduleStoreSnapshot snapshot;
        lock (_gate) snapshot = _state;
        return _repository.SaveAsync(snapshot, ct);
    }

    private void ReplaceScheduleLocked(ScheduleDefinition updated)
        => _state = _state with
        {
            Schedules = _state.Schedules.Select(s => s.Id == updated.Id ? updated : s).ToArray()
        };

    private ScheduleDefinition GetRequiredLocked(Guid id)
        => _state.Schedules.FirstOrDefault(s => s.Id == id)
           ?? throw new KeyNotFoundException($"Schedule {id} not found.");

    private void EnsureInit()
    {
        if (!_initialized) throw new InvalidOperationException("ScheduleEngine.InitializeAsync must be called first.");
    }
}
