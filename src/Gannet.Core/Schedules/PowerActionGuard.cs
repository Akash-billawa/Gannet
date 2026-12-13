using Gannet.Core.Queues;

namespace Gannet.Core.Schedules;

/// <summary>
/// Single-active, 60-second cancellable power guard. A single Interlocked state
/// gate makes cancel-vs-execute race-free: exactly one of CancelCountdown and
/// the timer commit can win.
/// </summary>
public sealed class PowerActionGuard : IPowerActionGuard
{
    private static readonly TimeSpan CountdownFloor = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time;
    private readonly ISystemPowerExecutor _executor;
    private CancellationTokenSource? _timerCts;
    private Task? _timerTask;
    private IQueueManager? _attachedQueue;
    private Guid _requestId;
    private PostQueueActionKind _pendingAction;
    private string? _activeReason;
    private DateTimeOffset _deadlineUtc;
    private int _commitState; // 0 = counting down, 1 = canceled, 2 = committed
    private Func<bool>? _preExecuteCheck;

    public PowerActionGuard(TimeProvider? timeProvider = null, ISystemPowerExecutor? executor = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _executor = executor ?? new WindowsSystemPowerExecutor();
    }

    public PowerCountdownState State { get; private set; } = PowerCountdownState.Idle;
    public PostQueueActionKind PendingAction => State == PowerCountdownState.Idle ? PostQueueActionKind.None : _pendingAction;
    public string? ActiveReason => State == PowerCountdownState.Idle ? null : _activeReason;
    public Func<bool>? PreExecuteCheck
    {
        get => _preExecuteCheck;
        set => _preExecuteCheck = value;
    }

    public int RemainingSeconds
    {
        get
        {
            if (State != PowerCountdownState.CountingDown) return 0;
            return Math.Max(0, (int)Math.Ceiling((_deadlineUtc - _time.GetUtcNow()).TotalSeconds));
        }
    }

    public event EventHandler<PowerCountdownTickEventArgs>? CountdownTick;
    public event EventHandler<PowerActionResult>? ActionCompleted;

    public Task<bool> RequestPowerActionAsync(PostQueueActionKind action, string reason,
        TimeSpan? countdownDuration = null, CancellationToken ct = default)
    {
        if (action == PostQueueActionKind.None) return Task.FromResult(false);
        // Single-active gate: reject while a request is already counting down or executing.
        if (State is PowerCountdownState.CountingDown or PowerCountdownState.Executing)
            return Task.FromResult(false);

        // Reset state from any finished previous request (Idle/Canceled/Completed/Failed).
        Interlocked.Exchange(ref _commitState, 0);
        if (_timerCts is { } staleCts)
        {
            try { staleCts.Cancel(); } catch { }
            try { staleCts.Dispose(); } catch { }
            _timerCts = null;
        }
        _timerTask = null;

        // Dedup: no overlapping countdowns.
        if (Interlocked.CompareExchange(ref _commitState, 0, 0) != 0) return Task.FromResult(false);

        var duration = countdownDuration ?? CountdownFloor;
        if (duration < CountdownFloor) duration = CountdownFloor; // hard 60 s floor

        _requestId = Guid.NewGuid();
        _pendingAction = action;
        _activeReason = reason;
        _deadlineUtc = _time.GetUtcNow() + duration;
        State = PowerCountdownState.CountingDown;
        CountdownTick?.Invoke(this, new PowerCountdownTickEventArgs(_requestId,
            (int)Math.Ceiling(duration.TotalSeconds), State, reason));

        // Deterministic tests inject a fake clock and drive TickAsync themselves;
        // only the real system clock needs an autonomous timer.
        if (_time == TimeProvider.System)
        {
            _timerCts = new CancellationTokenSource();
            var token = _timerCts.Token;
            _timerTask = Task.Run(async () =>
            {
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        await Task.Delay(1000, token).ConfigureAwait(false);
                        await TickAsync().ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
            });
        }
        return Task.FromResult(true);
    }

    /// <summary>Deterministic clock pulse; also used by the production timer loop.</summary>
    public async Task TickAsync(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _commitState) != 0 || State != PowerCountdownState.CountingDown) return;
        var remaining = Math.Max(0, (int)Math.Ceiling((_deadlineUtc - _time.GetUtcNow()).TotalSeconds));
        CountdownTick?.Invoke(this, new PowerCountdownTickEventArgs(_requestId, remaining, State, _activeReason));
        if (_time.GetUtcNow() >= _deadlineUtc) await CommitAndExecuteAsync(ct).ConfigureAwait(false);
    }

    public bool CancelCountdown(string cancelReason = "CanceledByUser")
    {
        if (Interlocked.CompareExchange(ref _commitState, 1, 0) != 0) return false;
        _timerCts?.Cancel();
        State = PowerCountdownState.Canceled;
        CountdownTick?.Invoke(this, new PowerCountdownTickEventArgs(_requestId, RemainingSeconds, State, cancelReason));
        return true;
    }

    public Task<PowerActionResult?> ExecuteImmediatelyAsync(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _commitState, 2, 0) != 0) return Task.FromResult<PowerActionResult?>(null);
        _timerCts?.Cancel();
        return CommitAndExecuteAsync(ct);
    }

    public void AttachToQueueManager(IQueueManager queueManager)
    {
        ArgumentNullException.ThrowIfNull(queueManager);
        DetachFromQueueManager();
        _attachedQueue = queueManager;
        _attachedQueue.QueueCompleted += OnQueueCompleted;
    }

    private void DetachFromQueueManager()
    {
        if (_attachedQueue is not null) _attachedQueue.QueueCompleted -= OnQueueCompleted;
        _attachedQueue = null;
    }

    private async void OnQueueCompleted(object? sender, QueueCompletedEventArgs e)
    {
        if (e.EffectivePostAction == PostQueueActionKind.None) return;
        await RequestPowerActionAsync(e.EffectivePostAction,
            $"Queue finished with {e.CompletedCount} completed downloads.").ConfigureAwait(false);
    }

    private async Task<PowerActionResult?> CommitAndExecuteAsync(CancellationToken ct)
    {
        State = PowerCountdownState.Executing;
        if (_preExecuteCheck is { } check)
        {
            bool canExecute;
            try
            {
                canExecute = check();
            }
            catch
            {
                canExecute = false;
            }
            if (!canExecute)
            {
                var blocked = new PowerActionResult(_requestId, _pendingAction, false,
                    "Downloads became active", _time.GetUtcNow());
                State = PowerCountdownState.Failed;
                ActionCompleted?.Invoke(this, blocked);
                return blocked;
            }
        }
        try
        {
            var result = await _executor.ExecuteAsync(_pendingAction, _activeReason ?? "Queue completed", _requestId, ct)
                .ConfigureAwait(false);
            State = result.Succeeded ? PowerCountdownState.Completed : PowerCountdownState.Failed;
            ActionCompleted?.Invoke(this, result);
            return result;
        }
        catch (Exception ex)
        {
            var failed = new PowerActionResult(_requestId, _pendingAction, false, ex.Message, _time.GetUtcNow());
            State = PowerCountdownState.Failed;
            ActionCompleted?.Invoke(this, failed);
            return failed;
        }
    }

    public ValueTask DisposeAsync()
    {
        _timerCts?.Cancel();
        DetachFromQueueManager();
        _timerCts?.Dispose();
        return ValueTask.CompletedTask;
    }
}
