using System;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): every seeding mutation goes through the shared Gate.
// Pause/resume/force-stop never delete payload; resume fires PositionRestorer
// because aria2 pause places the seed at the front of the queue (T3).
public sealed record SeedActionResult(bool Allowed, string Kind, string Reason, bool PositionRestored);

public sealed class SeedController
{
    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate;

    public SeedController(TorrentJournal journal, TorrentActionGatePolicy? gate = null)
    { _journal = journal; _gate = gate ?? new TorrentActionGatePolicy(); }

    private bool Permitted(TorrentAutonomyLevel level, bool isPrivateTorrent, string action,
        DateTimeOffset now, DateTimeOffset? lastAutomatic, int actionsToday)
    {
        var d = _gate.Evaluate(level, isPrivateTorrent, false, now, lastAutomatic, actionsToday, null);
        _journal.Append(JournalEvent.Create("gate.decision", evidence: new
        {
            action, allowed = d.Allowed, reason = d.Reason, private_torrent = isPrivateTorrent
        }));
        return d.Allowed;
    }

    public SeedActionResult PauseSeed(string reaadmId, Func<string, bool> pause,
        TorrentAutonomyLevel level, bool isPrivateTorrent, DateTimeOffset now,
        DateTimeOffset? lastAutomatic = null, int actionsToday = 0)
    {
        if (!Permitted(level, isPrivateTorrent, "seed_pause", now, lastAutomatic, actionsToday))
            return new SeedActionResult(false, "seed.paused", "gate_refused", false);
        var ok = pause(reaadmId);
        _journal.Append(JournalEvent.Create("seed.paused", evidence: new { reaadm_id = reaadmId, by = "user", engine_ok = ok }));
        return new SeedActionResult(ok, "seed.paused", ok ? "allowed" : "engine_error", false);
    }

    public SeedActionResult ResumeSeed(string reaadmId, Func<string, bool> resume,
        Func<string, bool> restorePosition,
        TorrentAutonomyLevel level, bool isPrivateTorrent, DateTimeOffset now,
        DateTimeOffset? lastAutomatic = null, int actionsToday = 0)
    {
        if (!Permitted(level, isPrivateTorrent, "seed_resume", now, lastAutomatic, actionsToday))
            return new SeedActionResult(false, "seed.resumed", "gate_refused", false);
        var ok = resume(reaadmId);
        var restored = ok && restorePosition(reaadmId);
        _journal.Append(JournalEvent.Create("seed.resumed", evidence: new
        {
            reaadm_id = reaadmId, by = "user", engine_ok = ok, position_restored = restored
        }));
        return new SeedActionResult(ok, "seed.resumed", ok ? "allowed" : "engine_error", restored);
    }

    // aria2.remove through the Gate. Payload is never deleted (hard invariant).
    public SeedActionResult ForceStopSeed(string reaadmId, Func<string, bool> remove,
        TorrentAutonomyLevel level, bool isPrivateTorrent, DateTimeOffset now,
        string reason = "user_force", DateTimeOffset? lastAutomatic = null, int actionsToday = 0)
    {
        if (!Permitted(level, isPrivateTorrent, "seed_force_stop", now, lastAutomatic, actionsToday))
            return new SeedActionResult(false, "seed.stopped", "gate_refused", false);
        var ok = remove(reaadmId); // engine remove only; no file deletion
        _journal.Append(JournalEvent.Create("seed.stopped", evidence: new
        {
            reaadm_id = reaadmId, reason, payload_preserved = true, engine_ok = ok
        }));
        return new SeedActionResult(ok, "seed.stopped", ok ? "allowed" : "engine_error", false);
    }
}
