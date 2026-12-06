using Gannet.Core.Persistence;

namespace Gannet.Core.Schedules;

/// <summary>Durable schedules.json through WP-1.1's atomic checksummed store.
/// In-flight power countdowns are NEVER persisted (crash => zero pending actions).</summary>
public sealed class JsonScheduleRepository : IScheduleRepository
{
    private const string FileName = "schedules.json";
    private readonly IAtomicJsonStore _store;

    public JsonScheduleRepository(IAtomicJsonStore store) => _store = store;

    public async Task<ScheduleStoreSnapshot> LoadAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<ScheduleStoreSnapshot>(FileName, ct).ConfigureAwait(false);
        if (loaded.Status != StoreLoadStatus.Valid || loaded.Value is null)
        {
            var empty = Empty();
            await SaveAsync(empty, ct).ConfigureAwait(false);
            return empty;
        }

        // WP-6.4 integration fix: partial/legacy stores may deserialize with null
        // collections; normalize them instead of throwing during startup recovery.
        var notices = (loaded.Value.PendingMissedRunNotices ?? Array.Empty<MissedRunNotice>())
            .Take(ScheduleStoreSnapshot.MaxPendingNotices).ToArray();
        var snapshot = loaded.Value with
        {
            Schedules = (loaded.Value.Schedules ?? Array.Empty<ScheduleDefinition>())
                .Select(s => s.Clamp()).ToArray(),
            SchemaVersion = 1
        };
        // PendingMissedRunNotices is init-only in the record; rebuild explicitly.
        snapshot = new ScheduleStoreSnapshot(snapshot.Schedules, snapshot.LastEvaluatedUtc,
            notices.Where(n => !n.Acknowledged).ToArray(), 1);
        return snapshot;
    }

    public Task SaveAsync(ScheduleStoreSnapshot snapshot, CancellationToken ct = default)
    {
        var bounded = new ScheduleStoreSnapshot(
            snapshot.Schedules.Select(s => s.Clamp()).ToArray(),
            snapshot.LastEvaluatedUtc,
            snapshot.PendingMissedRunNotices.Take(ScheduleStoreSnapshot.MaxPendingNotices).ToArray(),
            1);
        return _store.SaveAsync(FileName, "schedules", 1, bounded, ct);
    }

    private static ScheduleStoreSnapshot Empty()
        => new(Array.Empty<ScheduleDefinition>(), null, Array.Empty<MissedRunNotice>(), 1);
}
