namespace Gannet.Core.Queues;

public enum QueueState { Stopped, Running, Paused, Draining }
public enum QueueItemPriority { Low = 0, Normal = 1, High = 2 }
public enum QueueItemState { Pending, Active, Paused, Completed, Failed, Canceled }
public enum PostQueueActionKind { None, ExitApp, SleepSystem, HibernateSystem, ShutdownSystem }
public enum QueueFailurePolicy { ContinueOnFailure, StopQueueOnFailure }

public static class WellKnownQueueIds
{
    public static readonly Guid MainQueueId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public const string MainQueueName = "Main Queue";
}

public sealed record QueuePolicy(
    int MaxConcurrentDownloads = 3,
    long? MaxBandwidthBytesPerSecond = null,
    QueueFailurePolicy FailurePolicy = QueueFailurePolicy.ContinueOnFailure,
    PostQueueActionKind PostQueueAction = PostQueueActionKind.None,
    bool TriggerPostActionOnlyIfAllSucceeded = true)
{
    public QueuePolicy Clamp()
    {
        var ceiling = Security.ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads;
        var bandwidth = MaxBandwidthBytesPerSecond is > 0 ? MaxBandwidthBytesPerSecond : null;
        return this with { MaxConcurrentDownloads = Math.Clamp(MaxConcurrentDownloads, 1, ceiling), MaxBandwidthBytesPerSecond = bandwidth };
    }
}

public sealed record QueueItemEntry(
    Guid DownloadId,
    int OrderIndex,
    QueueItemPriority Priority,
    QueueItemState ItemState,
    DateTimeOffset AddedUtc,
    string? LastErrorCode = null,
    int RetryCount = 0);

public sealed record DownloadQueueDefinition(
    Guid Id,
    string Name,
    bool IsBuiltIn,
    QueueState State,
    QueuePolicy Policy,
    IReadOnlyList<QueueItemEntry> Items,
    string? PauseReason = null,
    bool RecoveredFromUncleanShutdown = false,
    PostQueueActionKind EffectivePostAction = PostQueueActionKind.None,
    string? PostActionSuppressedReason = null,
    bool RequiresCancellableCountdown = false,
    TimeSpan CountdownDuration = default);

public sealed record QueueStoreSnapshot(
    IReadOnlyList<DownloadQueueDefinition> Queues,
    int SchemaVersion = 1);

public sealed record QueueCompletedEventArgs(
    Guid QueueId,
    int CompletedCount,
    int FailedCount,
    PostQueueActionKind EffectivePostAction,
    bool RequiresCancellableCountdown,
    TimeSpan CountdownDuration);

public sealed record QueueStateChangedEventArgs(Guid QueueId, QueueState Previous, QueueState Current, string? Reason);
