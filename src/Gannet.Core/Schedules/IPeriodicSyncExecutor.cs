namespace Gannet.Core.Schedules;

public interface IPeriodicSyncExecutor
{
    Task<PeriodicSyncResult> CheckAsync(PeriodicSyncTarget target, ScheduleDefinition? previous,
        CancellationToken ct = default);
}
