namespace Gannet.Core.Schedules;

public interface IScheduleEngine : IAsyncDisposable
{
    event EventHandler<MissedRunNotice>? MissedRunDetected;
    event EventHandler<ScheduleDefinition>? ScheduleTriggered;

    Task InitializeAsync(CancellationToken ct = default);

    Task<ScheduleDefinition> CreateScheduleAsync(ScheduleDefinition schedule, CancellationToken ct = default);
    Task UpdateScheduleAsync(ScheduleDefinition schedule, CancellationToken ct = default);
    Task SetScheduleEnabledAsync(Guid scheduleId, bool enabled, CancellationToken ct = default);
    Task DeleteScheduleAsync(Guid scheduleId, CancellationToken ct = default);
    IReadOnlyList<ScheduleDefinition> GetSchedules();
    NextRunPreview? GetNextRunPreview(Guid scheduleId);
    IReadOnlyList<MissedRunNotice> GetPendingMissedRunNotices();
    Task AcknowledgeMissedRunAsync(Guid noticeId, bool runNow = false, CancellationToken ct = default);

    Task EvaluateNowAsync(CancellationToken ct = default);
    Task NotifySystemResumedAsync(CancellationToken ct = default);
    Task StartLoopAsync(CancellationToken ct = default);
    Task StopLoopAsync(CancellationToken ct = default);
}
