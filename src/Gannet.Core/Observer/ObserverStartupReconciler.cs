using System;
using System.Collections.Generic;

namespace Gannet.Core.Observer;

// TASK 0.72 (Phase B): on startup, backfill transitions from engine status
// without emitting duplicates. Deadlines/timeouts are persisted so a restart
// does not reset them.
public sealed class ObserverStartupReconciler
{
    private readonly HashSet<string> _backfilled = new(StringComparer.Ordinal);

    public bool NeedsBackfill(string reaadmId) => !_backfilled.Contains(reaadmId);

    public bool Backfill(string reaadmId, string observedState)
    {
        if (!NeedsBackfill(reaadmId)) return false;
        _backfilled.Add(reaadmId);
        return true;
    }
}
