using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.78 (R7): snapshot the previous value of every option a multi-key apply
// will touch; a 15 s keep/revert window follows. Single-key LIVE applies do NOT
// snapshot. Revert restores every touched key to its snapshot value.
public sealed class SnapshotService
{
    public const int WindowSeconds = 15;

    private readonly SettingsStore _store;
    private readonly TorrentJournal _journal;

    public SnapshotService(SettingsStore store, TorrentJournal journal)
    {
        _store = store; _journal = journal;
    }

    public bool ShouldSnapshot(IReadOnlyList<string> optionsTouched)
        => optionsTouched.Count >= 2;

    public SettingSnapshot Create(IReadOnlyList<string> optionsTouched, DateTimeOffset now)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var o in optionsTouched.Distinct(StringComparer.Ordinal))
            values[o] = _store.GetGlobal(o)?.Value; // null = was unset
        var snap = new SettingSnapshot(NewId(), values, now);
        _store.PutSnapshot(snap);
        Journal("settings.snapshot_created", new { snapshot_id = snap.SnapshotId, key_count = values.Count });
        return snap;
    }

    // Revert every touched key through the supplied applier delegate. Returns
    // the number of keys restored. value==null means "restore to unset".
    public int Revert(string snapshotId, Func<string, string?, bool> restore, DateTimeOffset now, string reason)
    {
        var snap = _store.GetSnapshot(snapshotId);
        if (snap is null) return 0;
        var restored = 0;
        foreach (var kv in snap.Values)
            if (restore(kv.Key, kv.Value)) restored++;
        _store.PutSnapshot(snap with { Phase = "reverted" });
        Journal("settings.rollback_completed", new { snapshot_id = snapshotId,
            key_count = restored, reason });
        return restored;
    }

    public bool IsExpired(SettingSnapshot snap, DateTimeOffset now, string reason = "timeout")
    {
        if (now - snap.CreatedAt < TimeSpan.FromSeconds(WindowSeconds)) return false;
        if (snap.Phase == "pending")
        {
            _store.PutSnapshot(snap with { Phase = "discarded" });
            Journal("settings.snapshot_discarded", new { snapshot_id = snap.SnapshotId, reason });
        }
        return true;
    }

    public void Keep(string snapshotId)
    {
        var snap = _store.GetSnapshot(snapshotId);
        if (snap is null) return;
        _store.PutSnapshot(snap with { Phase = "kept" });
        Journal("settings.snapshot_discarded", new { snapshot_id = snapshotId, reason = "user_keep" });
    }

    private static string NewId() => "snap-" + Guid.NewGuid().ToString("N");
    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
