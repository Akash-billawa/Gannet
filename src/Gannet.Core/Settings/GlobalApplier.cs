using System;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.78 (R2): the ONLY path that calls changeGlobalOption. Classification
// is checked first (non-live globals are refused to new-downloads-only), then
// the Gate, then change + read-back within 2 s. Normalization (50K -> 51200)
// is a valid success, not drift.
public sealed class GlobalApplier
{
    public delegate bool ChangeGlobal(string option, string value);
    public delegate string? GetGlobal(string option);

    private readonly SettingsStore _store;
    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate;

    public GlobalApplier(SettingsStore store, TorrentJournal journal, TorrentActionGatePolicy? gate = null)
    {
        _store = store; _journal = journal; _gate = gate ?? new TorrentActionGatePolicy();
    }

    public SettingApplyReceipt Apply(
        string option, string intendedValue, TorrentAutonomyLevel level, bool isPrivateTorrent,
        DateTimeOffset now, DateTimeOffset? lastAutomaticActionUtc, int automaticActionsToday,
        ChangeGlobal change, GetGlobal get, string cause = "user")
    {
        var cls = OptionClassification.ClassifyGlobal(option);
        if (cls == OptionClass.ADD_ONLY)
        {
            Journal("settings.apply_refused", new { scope = "global", option, reason = "new_downloads_only" });
            return SettingApplyReceipt.Deferred(option, intendedValue, "new_downloads_only", now);
        }

        var decision = _gate.Evaluate(level, isPrivateTorrent, false, now,
            lastAutomaticActionUtc, automaticActionsToday, null);
        Journal("gate.decision", new { action = "global_apply", allowed = decision.Allowed,
            reason = decision.Reason, option, scope = "global" });
        if (!decision.Allowed)
        {
            Journal("settings.apply_refused", new { scope = "global", option, reason = decision.Reason });
            return SettingApplyReceipt.Refused(option, intendedValue, decision.Reason, now);
        }

        if (!change(option, intendedValue))
        {
            Journal("settings.global_applied", new { option, intended = intendedValue,
                read_back = (string?)null, status = "engine_error", source = "user", cause });
            return new SettingApplyReceipt(option, intendedValue, null, "engine_error", "engine refused", now);
        }

        var started = DateTimeOffset.UtcNow;
        var readBack = get(option);
        var ms = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
        var normalized = !string.Equals(readBack, intendedValue, StringComparison.Ordinal)
            && OptionValueNormalizer.IsNormalization(intendedValue, readBack, out var canonical)
            && canonical is not null;
        var match = string.Equals(readBack, intendedValue, StringComparison.Ordinal) || normalized;

        if (match)
        {
            var status = normalized ? "applied_normalized" : "applied";
            Journal("settings.global_applied", new { option, intended = intendedValue, read_back = readBack,
                status, source = "user", cause, read_back_ms = ms });
            if (string.Equals(cause, "user", StringComparison.OrdinalIgnoreCase))
                _store.SetGlobal(option, normalized ? readBack : intendedValue, SettingSource.User, now);
            return SettingApplyReceipt.Applied(option, intendedValue, readBack, ms, now, normalized);
        }

        Journal("settings.global_applied", new { option, intended = intendedValue, read_back = readBack,
            status = "drift_detected", source = "user", cause, read_back_ms = ms });
        return new SettingApplyReceipt(option, intendedValue, readBack, "drift_detected",
            $"read-back {readBack ?? "null"} != intended {intendedValue}", now, ms);
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
