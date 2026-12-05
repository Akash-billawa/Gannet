using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Queue;

// TASK 0.77 (R1/R3): deterministic lane assignment, slot math, score order,
// pin management, position restoration and reconciliation. All pure except the
// journal side effects and injected engine seams.
public static class LaneAssigner
{
    public static QueueLane Assign(int priority, bool isSeeding, bool doctorNeedsAttention,
        TimeSpan noProgress, DateTimeOffset? lastActivity = null)
    {
        if (isSeeding) return QueueLane.seeding;
        if (doctorNeedsAttention && noProgress >= TimeSpan.FromHours(1)) return QueueLane.dead;
        if (priority >= 8) return QueueLane.high_priority;
        if (priority <= 2) return QueueLane.low_priority;
        return QueueLane.normal;
    }
}

public static class QueueSlotCalculator
{
    public static IReadOnlyList<QueueEngineRow> ActiveDownloads(QueueEngineSnapshot s)
        => s.Rows.Where(r => r.Status == "active" && !r.Seeder).ToList();
    public static IReadOnlyList<QueueEngineRow> ActiveSeeds(QueueEngineSnapshot s)
        => s.Rows.Where(r => r.Status == "active" && r.Seeder).ToList();
    // TASK 0.81 (C1 / R5): when the cap resolver is enabled, its effective -j
    // is authoritative; otherwise the raw engine value is used. Null = disabled.
    public static Func<int?>? EffectiveMaxConcurrentProvider { get; set; }

    public static int FreeSlots(QueueEngineSnapshot s)
    {
        var effective = EffectiveMaxConcurrentProvider?.Invoke();
        var max = effective ?? s.MaxConcurrent;
        return Math.Max(0, max - ActiveDownloads(s).Count);
    }
}

public static class ScoreModel
{
    public const int PriorityWeightMax = 10;                 // F18_forward: pluggable slot
    public const int HighLaneWeight = 30;                    // review: high > normal > low > dead
    public const int NormalLaneWeight = 20;
    public const int LowLaneWeight = 10;
    public const int DeadLaneWeight = 0;
    public const int DeadlineWeight = 0;                     // F19_forward: no scheduler input in 0.77
    public const int StallPenalty = -2;                      // Doctor stall diagnosis

    public static int LaneRank(QueueLane lane) => lane switch
    {
        QueueLane.high_priority => 0, QueueLane.normal => 1, QueueLane.low_priority => 2,
        QueueLane.dead => 3, QueueLane.seeding => 4, _ => 5
    };

    public static double Score(QueueRow row, DateTimeOffset? now = null)
    {
        var laneWeight = row.Lane switch
        {
            QueueLane.high_priority => HighLaneWeight,
            QueueLane.normal => NormalLaneWeight,
            QueueLane.low_priority => LowLaneWeight,
            _ => DeadLaneWeight
        };
        var activity = (now ?? DateTimeOffset.UtcNow) - row.last_activity;
        var activityWeight = Math.Max(0, 60 - (int)activity.TotalSeconds / 60);
        return row.priority + DeadlineWeight + activityWeight + laneWeight + row.stall_penalty;
    }
}

public sealed class PinManager
{
    private readonly QueueStore _store;
    private readonly TorrentJournal? _journal;
    public PinManager(QueueStore store, TorrentJournal? journal = null) { _store = store; _journal = journal; }

    public void Pin(string id, string reason = "user_drag", DateTimeOffset? now = null)
    {
        var r = _store.Get(id); if (r is null) return;
        r.pinned = true; r.pinned_reason = reason; _store.Update(r, "user", now);
        _journal?.Append(JournalEvent.Create("queue.pinned", evidence: new { reaadm_id = id, reason }));
    }

    public void Unpin(string id, DateTimeOffset? now = null)
    {
        var r = _store.Get(id); if (r is null) return;
        var to = _store.NextPosition();
        r.pinned = false; r.pinned_reason = ""; r.position = to; _store.Update(r, "user", now);
        _journal?.Append(JournalEvent.Create("queue.unpinned", evidence: new { reaadm_id = id, to_pos = to }));
    }

    public bool ReorderWhilePinned(string id, int newPosition, DateTimeOffset? now = null, bool locked = false)
    {
        var r = _store.Get(id); if (r is null) return false;
        if (locked) return false; // queue.pinned_locked never reordered
        var from = r.position ?? -1;
        r.position = newPosition; r.pinned = true; r.pinned_reason = "user_drag";
        _store.Update(r, "user", now);
        _journal?.Append(JournalEvent.Create("queue.reordered",
            evidence: new { reaadm_id = id, from_pos = from, to_pos = newPosition, pinned = true, cause = "user_drag" }));
        return true;
    }

    public IReadOnlyList<QueueRow> ScoreSort(IEnumerable<QueueRow> rows, DateTimeOffset? now = null)
        => rows.Where(r => !r.pinned).OrderBy(r => ScoreModel.LaneRank(r.Lane)).ThenByDescending(r => ScoreModel.Score(r, now))
            .ThenByDescending(r => r.last_activity).ThenBy(r => r.sequence).ToList();
}

public sealed class PositionRestorer
{
    private readonly QueueStore _store;
    private readonly TorrentJournal? _journal;
    public PositionRestorer(QueueStore store, TorrentJournal? journal = null) { _store = store; _journal = journal; }

    // injected seams: changePosition(gid,pos) -> bool; readWaiting() -> ordered gid list
    public bool Restore(string id, string gid, Func<string, int, bool> changePosition,
        Func<IReadOnlyList<string>> readWaiting, DateTimeOffset? now = null)
    {
        var row = _store.Get(id); if (row?.position is null) return false;
        var target = row.position.Value;
        // TASK 0.78 / DP-78-04: capture the engine's ACTUAL position BEFORE the
        // POS_SET, so the journal records the real front-jump distance. Previously
        // from_pos was read after changePosition (== target), so position.restored
        // could not distinguish a genuine restore from a no-op — an audit-trail
        // defect (DeepSeek verdict 2026-11-19, case (c)).
        var before = readWaiting().ToList().IndexOf(gid);
        if (!changePosition(gid, target)) return false;
        var order = readWaiting();
        var idx = order.ToList().IndexOf(gid);
        if (idx == target)
        {
            Journal("position.restored", new { reaadm_id = id, from_pos = before, to_pos = target, cause = "resume_restore" });
            return true;
        }
        // one retry (re-capture the pre-change position on the retry too)
        var beforeRetry = readWaiting().ToList().IndexOf(gid);
        if (changePosition(gid, target))
        {
            order = readWaiting();
            if (order.ToList().IndexOf(gid) == target)
            {
                Journal("position.restored", new { reaadm_id = id, from_pos = beforeRetry, to_pos = target, cause = "resume_restore" });
                return true;
            }
        }
        Journal("queue.reconcile_failed", new { reaadm_id = id, expected = target, actual = order.ToList().IndexOf(gid) });
        return false;
    }

    private void Journal(string kind, object evidence) => _journal?.Append(JournalEvent.Create(kind, evidence: evidence));
}

public sealed class QueueReconciler
{
    private readonly QueueStore _store;
    private readonly TorrentJournal? _journal;
    public QueueReconciler(QueueStore store, TorrentJournal? journal = null) { _store = store; _journal = journal; }

    public int Reconcile(IReadOnlyList<string> engineOrder, Func<string, int, bool> changePosition, string reason = "reaadm_start")
    {
        var fixes = 0;
        foreach (var row in _store.All().Where(r => !r.pinned).OrderBy(r => r.position ?? int.MaxValue))
        {
            if (row.position is null || !engineOrder.Contains(row.reaadm_id)) continue;
            var actual = engineOrder.ToList().IndexOf(row.reaadm_id);
            if (actual == row.position.Value) continue;
            // pseudo-gid is the reaadm_id in tests; real Shell maps via row's gid.
            if (changePosition(row.reaadm_id, row.position.Value)) fixes++;
        }
        _journal?.Append(JournalEvent.Create("queue.reconciled",
            evidence: new { reason, fixes_applied = fixes, diff = fixes }));
        return fixes;
    }
}
