using System;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Settings;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1 / R2/R4): applies a resolver-produced cap through F7's
// GlobalApplier (cause=resolver) via the shared Gate, persists last-applied on
// successful read-back, and journals the result.
public sealed class CapApplyService
{
    private readonly SettingsStore _settings;
    private readonly CapResolverStore _caps;
    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate = new();

    public CapApplyService(SettingsStore settings, CapResolverStore caps, TorrentJournal journal)
    { _settings = settings; _caps = caps; _journal = journal; }

    public SettingApplyReceipt Apply(string option, long value, string cause, DateTimeOffset now,
        GlobalApplier.ChangeGlobal change, GlobalApplier.GetGlobal get,
        TorrentAutonomyLevel level = TorrentAutonomyLevel.Automatic, bool isPrivate = false,
        DateTimeOffset? lastAutomatic = null, int actionsToday = 0)
    {
        var decision = _gate.Evaluate(level, isPrivate, false, now, lastAutomatic, actionsToday, null);
        _journal.Append(JournalEvent.Create("gate.decision", evidence: new
        {
            action = "apply_resolved_cap", allowed = decision.Allowed, reason = decision.Reason
        }));
        if (!decision.Allowed)
            return SettingApplyReceipt.Refused(option, value.ToString(), decision.Reason, now);

        var receipt = new GlobalApplier(_settings, _journal, _gate).Apply(
            option, value.ToString(), level, isPrivate, now, null, 0, change, get, cause);

        if (receipt.Status is "applied" or "applied_normalized")
        {
            _caps.SetLastApplied(option, value, now);
            _journal.Append(JournalEvent.Create("caps.applied", evidence: new
            {
                option, previous = _caps.GetLastApplied(option), @new = value, cause, debounce_s = 0
            }));
        }
        return receipt;
    }
}
