using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.78 (R6): apply an option with a temporary expiry (persisted). On
// expiry the original value is restored via the correct applier; the revert is
// journaled. Expired entries are reverted on Gannet start before any other action.
public sealed class TryForAWhile
{
    public static readonly int[] PresetMinutes = { 5, 15, 60, 240, 1440 };

    private readonly SettingsStore _store;
    private readonly TorrentJournal _journal;

    public TryForAWhile(SettingsStore store, TorrentJournal journal)
    {
        _store = store; _journal = journal;
    }

    public TryStateRow Set(string key, string scope, string? originalValue, string tempValue,
        string applier, DateTimeOffset now, int minutes)
    {
        if (!PresetMinutes.Contains(minutes))
            throw new ArgumentOutOfRangeException(nameof(minutes), "expiry must be one of the F7 presets");
        var row = new TryStateRow(key, scope, originalValue, tempValue,
            now.AddMinutes(minutes), applier, now);
        _store.PutTry(row);
        return row;
    }

    public void Cancel(string key, Func<string, string?, bool> restore, DateTimeOffset now)
    {
        var row = _store.GetTry(key);
        if (row is null) return;
        restore(row.Key, row.OriginalValue);
        _store.DeleteTry(key);
        Journal("settings.try_reverted", new { key = row.Key, elapsed_s = 0L, cause = "cancel" });
    }

    // Revert all entries whose expiry has passed. Returns the number reverted.
    // cause = "expiry" normally, "expiry_recovered" when called on startup.
    public int RevertExpired(Func<TryStateRow, bool> restore, DateTimeOffset now, bool recovered = false)
    {
        var expired = _store.ExpiredTry(now);
        var reverted = 0;
        foreach (var row in expired)
        {
            if (restore(row))
            {
                _store.DeleteTry(row.Key);
                var elapsed = (long)(now - row.SetAt).TotalSeconds;
                Journal("settings.try_reverted", new { key = row.Key, elapsed_s = elapsed,
                    cause = recovered ? "expiry" : "expiry", recovered });
                reverted++;
            }
        }
        return reverted;
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
