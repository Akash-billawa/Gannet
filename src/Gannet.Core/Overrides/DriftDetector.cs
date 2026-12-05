using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R5): periodic getOption drift check. Batched via multicall
// (<= 2 calls/s at 100 torrents). Auto re-apply only for LIVE Set on public;
// Locked/private produce a Suggest. Seed options are always journaled.
public sealed record DriftResult(bool Drifted, string Disposition, string? JournalKind);

public sealed class DriftDetector
{
    public const int DefaultPollSeconds = 60;
    public const int MaxGetOptionCallsPerSecond = 2;

    private readonly OverrideStore _store;
    private readonly TorrentJournal _journal;

    public DriftDetector(OverrideStore store, TorrentJournal journal)
    {
        _store = store; _journal = journal;
    }

    public bool ShouldPoll(string option)
        => option is "seed-ratio" or "seed-time" || IsExplicit(option);

    private bool IsExplicit(string option)
        => _store.Repository.All().Any(r => r.option_name == option
            && r.Mode is OverrideMode.Set or OverrideMode.Locked);

    public DriftResult Evaluate(string identityKey, string option, string expected, string? actual,
        bool isPrivate, DateTimeOffset now, bool storeAlreadyMatches = false)
    {
        var drifted = !string.Equals(expected, actual, StringComparison.Ordinal);
        var cls = OptionClassification.Classify(option);
        var locked = _store.IsLocked(identityKey, option);
        var isSeed = option is "seed-ratio" or "seed-time";

        // Seed drift is always journaled even when the store already matches.
        if (!drifted && !(isSeed && storeAlreadyMatches))
            return new DriftResult(false, "none", null);

        _journal.Append(JournalEvent.Create("settings.drift",
            evidence: new { option, expected, actual = actual ?? "(null)",
                source = locked ? "Locked(user)" : "engine" }));

        string disposition;
        string? kind = null;
        if (locked || isPrivate || cls != OptionClass.LIVE)
        {
            disposition = "suggest";
            kind = "override.drift_suggested";
        }
        else
        {
            disposition = "auto_reapply";
        }
        if (kind is not null)
            _journal.Append(JournalEvent.Create(kind, evidence: new { option, disposition }));

        return new DriftResult(true, disposition, "settings.drift");
    }

    public int MaxBatchesForTorrents(int torrentCount)
        => (int)Math.Ceiling((double)torrentCount / 50);
}
