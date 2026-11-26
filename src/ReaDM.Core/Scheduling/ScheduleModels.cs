namespace ReaDM.Core.Schedules;

using ReaDM.Core.Queues;

public enum ScheduleKind { OneTime, Recurring, PeriodicSync }

[Flags]
public enum ScheduleDays
{
    None = 0,
    Monday = 1, Tuesday = 2, Wednesday = 4, Thursday = 8, Friday = 16, Saturday = 32, Sunday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekends = Saturday | Sunday,
    EveryDay = Weekdays | Weekends
}

public enum MissedRunPolicy { NotifyOnly, StartImmediatelyIfWithinWindow, StartImmediately }
public enum SyncOutcome { UpToDate, UpdateDetected, Failed }
public enum PowerCountdownState { Idle, CountingDown, Canceled, Executing, Completed, Failed }

public sealed record ScheduleDefinition(
    Guid Id,
    string Name,
    ScheduleKind Kind,
    Guid QueueId,
    bool Enabled,
    TimeOnly StartTime,
    TimeOnly? StopTime,
    ScheduleDays Days,
    MissedRunPolicy MissedPolicy,
    DateTimeOffset? OneTimeAtUtc = null,
    DateTimeOffset? LastTriggeredSlotUtc = null,
    TimeSpan? SyncInterval = null,
    string? TargetUrl = null,
    string? LastETag = null,
    string? LastModified = null,
    long? LastContentLength = null,
    int ConsecutiveFailures = 0)
{
    public const int MinimumSyncIntervalMinutes = 5;

    public ScheduleDefinition Clamp()
        => this with
        {
            SyncInterval = SyncInterval.HasValue && SyncInterval.Value < TimeSpan.FromMinutes(MinimumSyncIntervalMinutes)
                ? TimeSpan.FromMinutes(MinimumSyncIntervalMinutes)
                : SyncInterval,
            MissedPolicy = Enum.IsDefined(MissedPolicy) ? MissedPolicy : MissedRunPolicy.NotifyOnly
        };
}

public sealed record PeriodicSyncTarget(Guid ScheduleId, string Url, Guid QueueId, TimeSpan Interval);

public sealed record PeriodicSyncResult(
    SyncOutcome Outcome,
    string? ETag,
    string? LastModified,
    long? ContentLength,
    string? ErrorCode,
    string? Reason);

public sealed record MissedRunNotice(
    Guid Id,
    Guid ScheduleId,
    string Message,
    int MissedCount,
    DateTimeOffset MostRecentSlotUtc,
    bool Acknowledged = false);

public sealed record ScheduleStoreSnapshot(
    IReadOnlyList<ScheduleDefinition> Schedules,
    DateTimeOffset? LastEvaluatedUtc,
    IReadOnlyList<MissedRunNotice> PendingMissedRunNotices,
    int SchemaVersion = 1)
{
    public const int MaxPendingNotices = 50;
}

public sealed record NextRunPreview(
    DateTimeOffset? NextStartUtc,
    DateTimeOffset? NextStopUtc,
    bool IsCurrentlyInsideWindow,
    string Description);

public sealed record PowerCountdownTickEventArgs(
    Guid RequestId,
    int RemainingSeconds,
    PowerCountdownState State,
    string? Reason);

public sealed record PowerActionResult(
    Guid RequestId,
    PostQueueActionKind Action,
    bool Succeeded,
    string? Reason,
    DateTimeOffset CompletedUtc);
