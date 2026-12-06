using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Queue;

// TASK 0.77 (R1): queue CRUD with monotonic sequence and append-only journal.
public sealed class QueueStore
{
    private readonly QueueRepository _repo;
    private readonly TorrentJournal? _journal;
    private int _sequence;
    private readonly object _gate = new();

    public QueueStore(QueueRepository repo, TorrentJournal? journal = null)
    {
        _repo = repo; _journal = journal;
        _sequence = repo.All().Count == 0 ? 0 : repo.All().Max(r => r.sequence);
    }

    public QueueRepository Repository => _repo;

    public QueueRow Add(string reaadmId, QueueLane lane = QueueLane.normal, int priority = 5,
        int? position = null, string? infohashShort = null, string updatedBy = "system", DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            var row = new QueueRow
            {
                reaadm_id = reaadmId, lane = lane.ToString(), priority = priority,
                position = position ?? NextPosition(), sequence = ++_sequence,
                updated_at = now ?? DateTimeOffset.UtcNow, updated_by = updatedBy,
                infohash_short = infohashShort, last_activity = now ?? DateTimeOffset.UtcNow
            };
            _repo.Upsert(row);
            Journal("queue.added", new { reaadm_id = reaadmId, lane = row.lane, position = row.position });
            return row;
        }
    }

    public QueueRow? Get(string id) => _repo.Get(id);
    public IReadOnlyList<QueueRow> All() => _repo.All();

    public void Update(QueueRow row, string updatedBy = "system", DateTimeOffset? now = null)
    {
        row.updated_at = now ?? DateTimeOffset.UtcNow; row.updated_by = updatedBy;
        _repo.Upsert(row);
        Journal("queue.position.changed", new { reaadm_id = row.reaadm_id, position = row.position, by = updatedBy });
    }

    public int NextPosition() { var all = _repo.All(); return all.Count == 0 ? 0 : all.Max(r => r.position ?? -1) + 1; }

    public void PreserveOnRemove(string id, DateTimeOffset? now = null)
    {
        var row = _repo.Get(id); if (row is null) return;
        Journal("queue.position.preserved", new { reaadm_id = id, last_position = row.position });
    }

    public void ResetPosition(string id, string reason = "user_request", DateTimeOffset? now = null)
    {
        var row = _repo.Get(id); if (row is null) return;
        row.position = null; Update(row, "user");
        Journal("queue.position.reset", new { reaadm_id = id, reason });
    }

    private void Journal(string kind, object evidence)
        => _journal?.Append(JournalEvent.Create(kind, evidence: evidence));
}
