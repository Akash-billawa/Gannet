namespace Gannet.Core.Schedules;

using Gannet.Core.Queues;

public interface IPowerActionGuard : IAsyncDisposable
{
    PowerCountdownState State { get; }
    PostQueueActionKind PendingAction { get; }
    int RemainingSeconds { get; }
    string? ActiveReason { get; }
    Func<bool>? PreExecuteCheck { get => null; set { } }

    event EventHandler<PowerCountdownTickEventArgs>? CountdownTick;
    event EventHandler<PowerActionResult>? ActionCompleted;

    Task<bool> RequestPowerActionAsync(PostQueueActionKind action, string reason,
        TimeSpan? countdownDuration = null, CancellationToken ct = default);

    bool CancelCountdown(string cancelReason = "CanceledByUser");

    Task<PowerActionResult?> ExecuteImmediatelyAsync(CancellationToken ct = default);
}
