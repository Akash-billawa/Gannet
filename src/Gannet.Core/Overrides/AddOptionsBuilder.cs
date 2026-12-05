using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R3): merges stored Set/Locked overrides over defaults at ADD
// time for both the magnet and .torrent paths. Never calls changeOption.
public sealed class AddOptionsBuilder
{
    private readonly OverrideStore _store;
    private readonly TorrentJournal? _journal;

    public AddOptionsBuilder(OverrideStore store, TorrentJournal? journal = null)
    {
        _store = store; _journal = journal;
    }

    public IReadOnlyDictionary<string, string> Compose(
        IReadOnlyDictionary<string, string> defaults, string identityKey, bool isMagnet,
        DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var result = new Dictionary<string, string>(defaults, StringComparer.Ordinal);

        foreach (var row in _store.All(identityKey))
        {
            if (row.IsExpired(ts)) continue;
            if (row.Mode is OverrideMode.Set or OverrideMode.Locked)
                result[row.option_name] = row.value;
        }

        // T8: seed options always explicit, even when equal to defaults.
        if (!result.ContainsKey("seed-ratio")) result["seed-ratio"] = "1.0";
        if (!result.ContainsKey("seed-time")) result["seed-time"] = "0";

        // T6: magnets must never have bt-stop-timeout=0.
        if (isMagnet && (!result.TryGetValue("bt-stop-timeout", out var bt) || bt == "0"))
            result["bt-stop-timeout"] = "600";

        // T11: tracker rate-limit trap - refuse > 0, force 0.
        if (result.TryGetValue("bt-tracker-interval", out var interval)
            && double.TryParse(interval, out var v) && v > 0)
        {
            result["bt-tracker-interval"] = "0";
            _journal?.Append(JournalEvent.Create("override.value_rejected",
                evidence: new { option = "bt-tracker-interval", value = interval, reason = "tracker_rate_limit" }));
        }

        // RESTART-FRESH options are add-only here; never applied to active.
        foreach (var o in OptionClassification.RestartFresh)
            if (!result.ContainsKey(o)) result[o] = "";

        return result;
    }
}
