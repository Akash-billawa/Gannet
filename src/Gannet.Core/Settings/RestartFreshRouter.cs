using System;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.78 (R4): path options (dir/out/index-out) are NEVER applied to an
// active torrent (T2 trap). They are refused with an override.apply_deferred
// receipt and stored for next-add. The composer (AddOptionsBuilder) consumes
// the next-add list at add time.
public sealed class RestartFreshRouter
{
    private readonly SettingsStore _store;
    private readonly TorrentJournal _journal;

    public RestartFreshRouter(SettingsStore store, TorrentJournal journal)
    {
        _store = store; _journal = journal;
    }

    public SettingApplyReceipt Route(string option, string value, bool isActive, DateTimeOffset now)
    {
        if (!OptionClassification.RestartFresh.Contains(option, StringComparer.Ordinal))
            return SettingApplyReceipt.Refused(option, value, "not_a_path_option", now);

        if (isActive)
        {
            Journal("override.apply_deferred", new { option, reason = "RESTART_FRESH_forward_to_F20",
                next_effect = "on next add" });
            StoreForNextAdd(option, value);
            return SettingApplyReceipt.Deferred(option, value, "RESTART_FRESH_forward_to_F20", now);
        }

        // Stopped torrent / global path default: store for next add directly.
        StoreForNextAdd(option, value);
        Journal("settings.next_add_applied", new { option, stored = true });
        return new SettingApplyReceipt(option, value, null, "deferred", "stored for next add", now);
    }

    public IReadOnlyDictionary<string, string> NextAddOptions()
    {
        var result = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in _store.AllGlobal())
            if (OptionClassification.RestartFresh.Contains(row.Option, StringComparer.Ordinal) && row.Value is not null)
                result[row.Option] = row.Value;
        return result;
    }

    private void StoreForNextAdd(string option, string value)
        => _store.SetGlobal(option, value, SettingSource.User, DateTimeOffset.UtcNow);

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
