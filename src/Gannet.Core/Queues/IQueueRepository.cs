namespace Gannet.Core.Queues;

public interface IQueueRepository
{
    Task<QueueStoreSnapshot> LoadAndNormalizeAsync(CancellationToken ct = default);
    Task SaveAsync(QueueStoreSnapshot snapshot, CancellationToken ct = default);
}
