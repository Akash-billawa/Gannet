using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.78 (R5): compose a multi-option batch by classification — LIVE globals
// first, RESTART-RESUME per-torrent, RESTART-FRESH deferred to next-add, ADD-ONLY
// marked "new downloads". Snapshot (R7) and apply marker (R8) are written before
// any engine call. Partial failure rolls back only failed keys (2.7).
public sealed class BatchApplyService
{
    private readonly TorrentJournal _journal;

    public BatchApplyService(TorrentJournal journal) { _journal = journal; }

    public sealed record Plan(
        IReadOnlyList<string> LiveGlobal,
        IReadOnlyList<string> RestartResume,
        IReadOnlyList<string> RestartFresh,
        IReadOnlyList<string> AddOnly);

    public Plan Compose(IReadOnlyList<string> options)
    {
        var live = new List<string>(); var rr = new List<string>();
        var rf = new List<string>(); var add = new List<string>();
        foreach (var o in options)
        {
            switch (OptionClassification.ClassifyGlobal(o))
            {
                case OptionClass.LIVE: live.Add(o); break;
                case OptionClass.RESTART_RESUME: rr.Add(o); break;
                case OptionClass.RESTART_FRESH: rf.Add(o); break;
                default: add.Add(o); break;
            }
        }
        return new Plan(live, rr, rf, add);
    }

    public void Start(int optionCount, int torrentCount, string snapshotId)
        => Journal("settings.batch_started", new { option_count = optionCount,
            torrent_count = torrentCount, snapshot_id = snapshotId });

    public void Complete(int applied, int deferred, int failed)
        => Journal("settings.batch_completed", new { applied, deferred, failed });

    // Multicall is not atomic: only failed keys are rolled back.
    public int RollbackFailed(
        IReadOnlyDictionary<string, bool> results,
        Func<string, bool> restore,
        Func<string, string?> previous)
    {
        var rolled = 0;
        foreach (var kv in results)
        {
            if (kv.Value) continue;
            var prev = previous(kv.Key);
            if (prev is not null && restore(kv.Key)) rolled++;
            Journal("settings.batch_partial", new { option = kv.Key, rolled_back = prev is not null });
        }
        return rolled;
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
