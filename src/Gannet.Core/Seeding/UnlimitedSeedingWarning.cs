using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): one-time unlimited-seeding warning. The acknowledgement
// is persisted with the per-torrent goal so it never repeats.
public sealed record WarningDecision(bool Required, string Message);

public sealed class UnlimitedSeedingWarning
{
    public const string Message =
        "This torrent will seed indefinitely. Private trackers may require a minimum ratio — check your tracker rules.";

    private readonly SeedGoalStore _store;
    private readonly TorrentJournal _journal;

    public UnlimitedSeedingWarning(SeedGoalStore store, TorrentJournal journal)
    { _store = store; _journal = journal; }

    public WarningDecision Evaluate(string reaadmId, SeedGoal goal, DateTimeOffset now)
    {
        var unlimited = goal.RatioValue == 0.0 && (goal.TimeMinutes is null or 0)
            && goal.Mode is SeedGoalMode.Unlimited or SeedGoalMode.UntilIStop or SeedGoalMode.Ratio;
        if (!unlimited) return new WarningDecision(false, "");
        if (_store.Get(reaadmId)?.UnlimitedWarningAcknowledged == true)
            return new WarningDecision(false, "");

        _journal.Append(JournalEvent.Create("seed.unlimited_warning",
            evidence: new { reaadm_id = reaadmId, reason = "unlimited_seeding" }));
        return new WarningDecision(true, Message);
    }

    public void Acknowledge(string reaadmId, DateTimeOffset now) => _store.AcknowledgeWarning(reaadmId, now);
}
