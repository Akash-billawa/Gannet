using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1 / R4): on start, compare engine values with the persisted
// last-applied effective caps and reconcile (§2.8).
public sealed record ReconcileResult(string Option, long LastApplied, long Actual, string Resolution);

public sealed class CapReconciler
{
    private readonly CapResolverStore _store;
    private readonly TorrentJournal _journal;

    public CapReconciler(CapResolverStore store, TorrentJournal journal)
    { _store = store; _journal = journal; }

    public IReadOnlyList<ReconcileResult> Reconcile(Func<string, long?> getOption, DateTimeOffset now)
    {
        var results = new List<ReconcileResult>();
        foreach (var kv in _store.All())
        {
            var actual = getOption(kv.Key) ?? 0;
            if (actual == kv.Value)
            {
                results.Add(new ReconcileResult(kv.Key, kv.Value, actual, "matched"));
                continue;
            }
            var resolution = "reapplied"; // resolver is source of truth by default
            results.Add(new ReconcileResult(kv.Key, kv.Value, actual, resolution));
            _journal.Append(JournalEvent.Create("caps.reconciled", evidence: new
            {
                option = kv.Key, last_applied = kv.Value, actual_on_engine = actual,
                resolution, on_start = true
            }));
        }
        return results;
    }
}
