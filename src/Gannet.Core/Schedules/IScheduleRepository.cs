namespace Gannet.Core.Schedules;

public interface IScheduleRepository
{
    Task<ScheduleStoreSnapshot> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(ScheduleStoreSnapshot snapshot, CancellationToken ct = default);
}
