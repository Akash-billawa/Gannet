using Gannet.Core.Persistence;

namespace Gannet.Core.Queues;

/// <summary>WP-4.1 durable queues.json through WP-1.1's atomic checksummed store.</summary>
public sealed class JsonQueueRepository : IQueueRepository
{
    private const string FileName = "queues.json";
    private readonly IAtomicJsonStore _store;

    public JsonQueueRepository(IAtomicJsonStore store) => _store = store;

    public async Task<QueueStoreSnapshot> LoadAndNormalizeAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<QueueStoreSnapshot>(FileName, ct).ConfigureAwait(false);
        if (loaded.Status != StoreLoadStatus.Valid || loaded.Value?.Queues is null || loaded.Value.Queues.Count == 0)
        {
            var defaults = DefaultSnapshot();
            await SaveAsync(defaults, ct).ConfigureAwait(false);
            return defaults;
        }

        var normalized = new List<DownloadQueueDefinition>();
        foreach (var queue in loaded.Value.Queues)
        {
            var recovered = queue.State is QueueState.Running or QueueState.Draining;
            var state = recovered ? QueueState.Paused : queue.State;
            var items = queue.Items.Select(item => item.ItemState == QueueItemState.Active
                ? item with { ItemState = QueueItemState.Paused }
                : item).ToArray();
            normalized.Add(queue with
            {
                State = state,
                PauseReason = recovered ? "UncleanShutdown" : queue.PauseReason,
                RecoveredFromUncleanShutdown = recovered,
                Items = items,
                EffectivePostAction = PostQueueActionKind.None // NEVER auto-fire after load
            });
        }
        if (normalized.All(q => q.Id != WellKnownQueueIds.MainQueueId))
            normalized.Insert(0, MainQueue());
        var snapshot = new QueueStoreSnapshot(normalized, 1);
        await SaveAsync(snapshot, ct).ConfigureAwait(false);
        return snapshot;
    }

    public Task SaveAsync(QueueStoreSnapshot snapshot, CancellationToken ct = default)
        => _store.SaveAsync(FileName, "queues", 1, snapshot, ct);

    private static QueueStoreSnapshot DefaultSnapshot()
        => new(new[] { MainQueue() }, 1);

    private static DownloadQueueDefinition MainQueue()
        => new(WellKnownQueueIds.MainQueueId, WellKnownQueueIds.MainQueueName, true, QueueState.Stopped,
            new QueuePolicy(3), Array.Empty<QueueItemEntry>());
}
