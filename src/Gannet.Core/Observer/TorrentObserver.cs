using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Identity;
using Gannet.Core.Journal;

namespace Gannet.Core.Observer;

// TASK 0.72 (Phase B): the read-only Observer. Subscribes to WebSocket
// notifications and polls at the sizing budget, classifies transitions via the
// pure state engine, and appends journal events. It NEVER pauses, resumes,
// heals, or changes engine options - that is Gate work for a future feature.
public sealed class TorrentObserver
{
    private readonly TorrentJournal _journal;
    private readonly TorrentStateTransitionEngine _engine = new();
    private readonly ObserverPollScheduler _scheduler = new();
    private readonly ObserverStartupReconciler _reconciler = new();
    private readonly TorrentLogTap _logTap = new();
    private readonly TorrentIdentityMap _identity;
    private readonly object _gate = new();
    private int _failedPolls;

    public TorrentObserver(TorrentJournal journal, TorrentIdentityMap? identity = null)
    {
        _journal = journal;
        _identity = identity ?? new TorrentIdentityMap();
    }

    public TorrentIdentityMap Identity => _identity;
    public ObserverPollScheduler Scheduler => _scheduler;
    public TorrentLogTap LogTap => _logTap;

    public int PollTierMs(bool anyActive) => _scheduler.TierMs(anyActive);

    public void OnNotification(string reaadmId, string gid, string notificationName)
    {
        _identity.Bind(reaadmId, gid);
        // Notification presence confirms the next sampled transition (debounce bypass).
        if (notificationName.Equals("onDownloadStart", StringComparison.OrdinalIgnoreCase))
            RecordTransition(reaadmId, gid, new TorrentStateTransitionEngine.Transition(null, "Running", "notification"));
        else if (notificationName.Equals("onBtDownloadComplete", StringComparison.OrdinalIgnoreCase))
            RecordTransition(reaadmId, gid, new TorrentStateTransitionEngine.Transition("Seeding", "Complete", "notification"));
    }

    public TorrentStateTransitionEngine.Transition? OnPoll(string reaadmId, string gid,
        TorrentStateTransitionEngine.Status status, double? onDiskBytes = null, bool notificationSeen = false)
    {
        _identity.Bind(reaadmId, gid);
        _failedPolls = 0;
        var t = _engine.Evaluate(reaadmId, status, notificationSeen, onDiskBytes);
        if (t is not null) RecordTransition(reaadmId, gid, t);
        return t;
    }

    public void OnPollFailure()
    {
        _failedPolls++;
        if (_failedPolls >= 3)
            _journal.Append(JournalEvent.Create("rpc.lost", actor: "observer",
                evidence: new { failed_polls = _failedPolls }));
    }

    // Startup backfill from tellActive/tellWaiting/tellStopped - no duplicate events.
    public void ReconcileOnStartup(string reaadmId, string gid, string observedState)
    {
        if (_reconciler.Backfill(reaadmId, observedState))
            RecordTransition(reaadmId, gid,
                new TorrentStateTransitionEngine.Transition(null, observedState, "startup_backfill"),
                idempotencyKey: "startup:" + reaadmId + ":" + observedState);
    }

    // Alias used by startup/host wiring and tests.
    public bool ReconcileState(string reaadmId, string gid, string observedState)
    {
        var before = _journal.Count();
        ReconcileOnStartup(reaadmId, gid, observedState);
        return _journal.Count() > before;
    }

    private void RecordTransition(string reaadmId, string gid, TorrentStateTransitionEngine.Transition t,
        string? idempotencyKey = null)
    {
        var age = "as of " + DateTime.UtcNow.ToString("HH:mm:ss") + "Z";
        _journal.Append(JournalEvent.Create("observer.state.changed", reaadmId, gid,
            actor: "observer", evidence: new { from = t.From, to = t.To, reason = t.Reason, sample_age = age },
            idempotencyKey: idempotencyKey));
    }

    public static TorrentOperationalPosture ToPosture(string observerState) => observerState switch
    {
        "Queued" => TorrentOperationalPosture.Queued,
        "Running" or "Allocating" or "Verifying" => TorrentOperationalPosture.Downloading,
        "Seeding" => TorrentOperationalPosture.Seeding,
        "Paused(held)" => TorrentOperationalPosture.PausedByUser,
        "Parked" => TorrentOperationalPosture.Parked,
        "NeedsAttention" or "Error" => TorrentOperationalPosture.NeedsAttention,
        "Complete" => TorrentOperationalPosture.Completed,
        "Removed" => TorrentOperationalPosture.Error,
        _ => TorrentOperationalPosture.Downloading
    };
}
