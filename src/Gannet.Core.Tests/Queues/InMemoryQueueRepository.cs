using Gannet.Core.Queues;

namespace Gannet.Core.Tests.Queues;

internal sealed class InMemoryQueueRepository : IQueueRepository
{
    private readonly object _gate = new();
    private QueueStoreSnapshot _snapshot = new(Array.Empty<DownloadQueueDefinition>(), 1);

    public Task<QueueStoreSnapshot> LoadAndNormalizeAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_snapshot);
    }

    public Task SaveAsync(QueueStoreSnapshot snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate) _snapshot = snapshot;
        return Task.CompletedTask;
    }
}
