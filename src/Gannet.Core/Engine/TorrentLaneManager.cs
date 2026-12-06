using System;
using System.Collections.Generic;

namespace Gannet.Core.Engine;

// R1 (P0 Review blocker): deterministic per-lane hold/release so features 5
// (slot logic), 10 (resource linting), 20 (low-disk guard) and 22 (disk-full
// policy) can pause/resume a target lane without inventing their own state.
// Releasing one reason does not clear a different reason still held on the
// same lane; the lane resumes only when no hold reasons remain.
public sealed class TorrentLaneManager
{
    private readonly Dictionary<string, HashSet<TorrentHoldReason>> _holds =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TorrentQueueLane> _lanes =
        new(StringComparer.OrdinalIgnoreCase);

    public void Register(TorrentQueueLane lane)
    {
        if (lane is null || string.IsNullOrWhiteSpace(lane.LaneId)) return;
        _lanes[lane.LaneId] = lane;
        if (!_holds.ContainsKey(lane.LaneId)) _holds[lane.LaneId] = new HashSet<TorrentHoldReason>();
    }

    public bool TryGet(string laneId, out TorrentQueueLane lane)
        => _lanes.TryGetValue(laneId ?? string.Empty, out lane!);

    public void HoldLane(string laneId, TorrentHoldReason reason)
    {
        if (string.IsNullOrWhiteSpace(laneId) || reason == TorrentHoldReason.None) return;
        if (!_holds.TryGetValue(laneId, out var set)) { set = new HashSet<TorrentHoldReason>(); _holds[laneId] = set; }
        set.Add(reason);
    }

    public void ReleaseLane(string laneId, TorrentHoldReason reason)
    {
        if (string.IsNullOrWhiteSpace(laneId) || !_holds.TryGetValue(laneId, out var set)) return;
        set.Remove(reason);
    }

    public bool IsLanePaused(string laneId)
        => _holds.TryGetValue(laneId ?? string.Empty, out var set) && set.Count > 0;

    public IReadOnlySet<TorrentHoldReason> Holds(string laneId)
        => _holds.TryGetValue(laneId ?? string.Empty, out var set)
            ? new HashSet<TorrentHoldReason>(set)
            : new HashSet<TorrentHoldReason>();
}
