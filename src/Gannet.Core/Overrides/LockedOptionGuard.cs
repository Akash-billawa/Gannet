using System;
using Gannet.Core.Journal;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R4): called by every automatic caller (healer, scheduler, rules,
// controller, watchdog) before changing an option. Locked is a Gannet semantic
// enforced here and in the Gate, never in aria2.
public sealed class LockedOptionGuard
{
    private readonly OverrideStore _store;
    private readonly TorrentJournal? _journal;

    public LockedOptionGuard(OverrideStore store, TorrentJournal? journal = null)
    {
        _store = store; _journal = journal;
    }

    public bool CanChange(string identityKey, string option, string caller, DateTimeOffset? now = null)
    {
        if (!_store.IsLocked(identityKey, option)) return true;
        _journal?.Append(JournalEvent.Create("gate.decision",
            evidence: new { action = "auto_change", allowed = false, reason = "locked",
                option, contributor = caller, at = now ?? DateTimeOffset.UtcNow }));
        return false;
    }

    public bool IsLockedReadOnly(string identityKey, string option) => _store.IsLocked(identityKey, option);

    public static readonly string[] Callers =
        { "healer", "scheduler", "rules", "controller", "watchdog" };
}
