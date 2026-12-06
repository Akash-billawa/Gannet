namespace Gannet.Core.Schedules;

using Gannet.Core.Queues;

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

/// <summary>The module's single weekly day mask: used by queue schedules
/// (<see cref="ScheduleDefinition.Days"/>) and bandwidth windows
/// (<see cref="ScheduleWindow.Days"/>), so callers never convert between two
/// day representations.</summary>
public static class ScheduleDaysExtensions
{
    public static ScheduleDays ToMask(this DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => ScheduleDays.Monday,
        DayOfWeek.Tuesday => ScheduleDays.Tuesday,
        DayOfWeek.Wednesday => ScheduleDays.Wednesday,
        DayOfWeek.Thursday => ScheduleDays.Thursday,
        DayOfWeek.Friday => ScheduleDays.Friday,
        DayOfWeek.Saturday => ScheduleDays.Saturday,
        DayOfWeek.Sunday => ScheduleDays.Sunday,
        _ => ScheduleDays.None
    };

    public static bool Includes(this ScheduleDays days, DayOfWeek day) => (days & day.ToMask()) != 0;

    /// <summary>The day before a single-day mask, used by overnight windows whose
    /// day mask applies to the start day.</summary>
    public static ScheduleDays PreviousDay(this ScheduleDays day) => day switch
    {
        ScheduleDays.Monday => ScheduleDays.Sunday,
        ScheduleDays.Tuesday => ScheduleDays.Monday,
        ScheduleDays.Wednesday => ScheduleDays.Tuesday,
        ScheduleDays.Thursday => ScheduleDays.Wednesday,
        ScheduleDays.Friday => ScheduleDays.Thursday,
        ScheduleDays.Saturday => ScheduleDays.Friday,
        ScheduleDays.Sunday => ScheduleDays.Saturday,
        _ => ScheduleDays.None
    };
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
