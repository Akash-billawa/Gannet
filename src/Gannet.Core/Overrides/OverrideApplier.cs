using System;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R2): the ONLY path that calls changeOption. Classification is
// checked before the Gate; every successful apply is confirmed by a getOption
// read-back within 2 s. Read-back is not the same as applied.
public sealed class OverrideApplier
{
    public delegate bool ChangeOption(string gid, string option, string value);
    public delegate string? GetOption(string gid, string option);

    private readonly OverrideStore _store;
    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate;

    public OverrideApplier(OverrideStore store, TorrentJournal journal, TorrentActionGatePolicy? gate = null)
    {
        _store = store; _journal = journal; _gate = gate ?? new TorrentActionGatePolicy();
    }

    public OverrideReceipt Apply(
        string identityKey, string gid, string option, string intendedValue,
        bool isActive, bool isPrivate, TorrentAutonomyLevel level, DateTimeOffset now,
        DateTimeOffset? lastAutomaticActionUtc, int automaticActionsToday,
        Func<string, string, bool> isLocked,
        ChangeOption change, GetOption get)
    {
        var cls = OptionClassification.Classify(option);
        if (cls == OptionClass.UNSUPPORTED)
            return OverrideReceipt.Refused(option, intendedValue, "unsupported_option", now);

        if (isActive && cls != OptionClass.LIVE)
        {
            var (reason, next) = cls switch
            {
                OptionClass.RESTART_RESUME => ("RESTART_RESUME_forward_to_F7", "on next restart"),
                OptionClass.RESTART_FRESH => ("RESTART_FRESH_forward_to_F20", "on next add"),
                _ => ("ADD_ONLY", "on next add")
            };
            Journal("override.apply_deferred", new { option, reason, next_effect = next });
            return OverrideReceipt.Deferred(option, intendedValue, next, now);
        }

        if (isLocked(identityKey, option))
        {
            Journal("gate.decision", new { action = "apply", allowed = false, reason = "locked",
                option, contributor = "." });
            return OverrideReceipt.Refused(option, intendedValue, "locked", now);
        }

        var decision = _gate.Evaluate(level, isPrivate, false, now,
            lastAutomaticActionUtc, automaticActionsToday, null);
        Journal("gate.decision", new { action = "apply", allowed = decision.Allowed,
            reason = decision.Reason, option });
        if (!decision.Allowed)
            return OverrideReceipt.Refused(option, intendedValue, decision.Reason, now);

        string? previous = _store.Get(identityKey, option)?.value;
        if (!change(gid, option, intendedValue))
        {
            Journal("settings.applied", new { option, intended = intendedValue, read_back = (string?)null, status = "engine_error" });
            return new OverrideReceipt(option, intendedValue, null, "engine_error", "engine refused the value", now);
        }

        var started = DateTimeOffset.UtcNow;
        var readBack = get(gid, option);
        var ms = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
        if (string.Equals(readBack, intendedValue, StringComparison.Ordinal))
        {
            Journal("settings.applied", new { option, intended = intendedValue, read_back = readBack,
                status = "applied", read_back_ms = ms });
            return new OverrideReceipt(option, intendedValue, readBack, "applied", "applied and read back", now, ms);
        }

        if (OptionValueNormalizer.IsNormalization(intendedValue, readBack, out var canonical)
            && canonical is not null)
        {
            Journal("settings.applied", new { option, intended = intendedValue, read_back = readBack,
                status = "applied_normalized", requested = intendedValue, canonical, read_back_ms = ms });
            // The store adopts the engine's canonical (normalized) form.
            var current = _store.Get(identityKey, option);
            if (current is not null)
                _store.Set(identityKey, option, canonical, "engine_normalized", current.reaadm_id);
            return new OverrideReceipt(option, intendedValue, readBack, "applied_normalized",
                $"{intendedValue} -> {readBack} (engine normalized)", now, ms);
        }

        Journal("settings.applied", new { option, intended = intendedValue, read_back = readBack,
            status = "drift_detected", read_back_ms = ms });
        Journal("override.reverted", new { option, reason = "read_back_mismatch", previous });
        if (previous is not null)
        {
            _store.Set(identityKey, option, previous, "revert",
                _store.Get(identityKey, option)?.reaadm_id ?? string.Empty);
        }
        return new OverrideReceipt(option, intendedValue, readBack, "drift_detected",
            $"engine reported back {readBack ?? "null"}, expected {intendedValue} - not applied", now, ms);
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
