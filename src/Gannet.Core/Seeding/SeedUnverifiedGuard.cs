using System;
using Gannet.Core.Journal;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): bt-seed-unverified exposure. Default false; when true the
// UI shows a warning. force-save=true on the goal-stop path keeps .aria2 and
// the session entry (T1 mitigation). No control file is ever deleted.
public sealed record UnverifiedDecision(bool Warning, string Message, bool ForceSaveOnStop);

public sealed class SeedUnverifiedGuard
{
    public const string WarningMessage =
        "Seeding without hash verification — the payload may be corrupt.";

    private readonly TorrentJournal _journal;

    public SeedUnverifiedGuard(TorrentJournal journal) { _journal = journal; }

    public UnverifiedDecision Evaluate(string reaadmId, bool btSeedUnverified)
    {
        if (btSeedUnverified)
            _journal.Append(JournalEvent.Create("seed.unverified_warning",
                evidence: new { reaadm_id = reaadmId, bt_seed_unverified = true }));
        return new UnverifiedDecision(btSeedUnverified,
            btSeedUnverified ? WarningMessage : "", ForceSaveOnStop: true);
    }
}
