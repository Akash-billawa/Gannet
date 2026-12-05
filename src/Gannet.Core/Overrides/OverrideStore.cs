using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R1): domain layer over OverrideRepository. Enforces value
// validation (T11 bt-tracker-interval, T6 bt-stop-timeout warning), mode
// transitions, expiry and append-only journal events.
public sealed class OverrideStore
{
    private readonly OverrideRepository _repo;
    private readonly TorrentJournal? _journal;

    public OverrideStore(OverrideRepository repo, TorrentJournal? journal = null)
    {
        _repo = repo; _journal = journal;
    }

    public OverrideRepository Repository => _repo;

    public OverrideRow? Get(string identityKey, string option, DateTimeOffset? now = null)
    {
        var row = _repo.Get(identityKey, option);
        if (row is null) return null;
        if (row.IsExpired(now ?? DateTimeOffset.UtcNow)) return null;
        return row;
    }

    public IReadOnlyList<OverrideRow> All(string identityKey) => _repo.All(identityKey);

    public bool IsLocked(string identityKey, string option)
        => Get(identityKey, option)?.Mode == OverrideMode.Locked;

    public bool Validate(string option, string value, out string? reason, DateTimeOffset? now = null)
    {
        reason = null;
        // T11: tracker rate-limit trap - bt-tracker-interval must stay 0.
        if (string.Equals(option, "bt-tracker-interval", StringComparison.Ordinal)
            && double.TryParse(value, out var v) && v > 0)
        {
            reason = "tracker_rate_limit";
            Journal("override.value_rejected", new { option, value, reason });
            return false;
        }
        return true;
    }

    public OverrideRow? Set(string identityKey, string option, string value, string source,
        string reaadmId, string identityKind = "bt_infohash", DateTimeOffset? now = null,
        DateTimeOffset? expiresAt = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        if (!Validate(option, value, out _, ts)) return null;
        var row = new OverrideRow
        {
            identity_key = identityKey, option_name = option, value = value,
            mode = nameof(OverrideMode.Set), source = source, set_at = ts,
            expires_at = expiresAt, reaadm_id = reaadmId, identity_kind = identityKind
        };
        _repo.Upsert(row);
        Journal("override.set", new { option, value, mode = "Set", identity_kind = identityKind });
        if (string.Equals(option, "bt-stop-timeout", StringComparison.Ordinal) && value == "0")
            Journal("override.warning", new { option, reason = "metadata_can_hang" });
        return row;
    }

    public OverrideRow? Lock(string identityKey, string option, DateTimeOffset? now = null)
    {
        var row = _repo.Get(identityKey, option);
        if (row is null) return null;
        row.mode = nameof(OverrideMode.Locked);
        row.set_at = now ?? DateTimeOffset.UtcNow;
        _repo.Upsert(row);
        Journal("override.locked", new { option });
        return row;
    }

    // Only an explicit user unlock action, Gate-journaled by the caller.
    public OverrideRow? Unlock(string identityKey, string option, DateTimeOffset? now = null)
    {
        var row = _repo.Get(identityKey, option);
        if (row is null) return null;
        row.mode = nameof(OverrideMode.Set);
        row.set_at = now ?? DateTimeOffset.UtcNow;
        _repo.Upsert(row);
        Journal("override.unlocked", new { option });
        return row;
    }

    public bool Unset(string identityKey, string option)
    {
        var wasLocked = IsLocked(identityKey, option);
        var removed = _repo.Remove(identityKey, option);
        if (removed) Journal("override.unset", new { option, preserved_locked_history = wasLocked });
        return removed;
    }

    private void Journal(string kind, object evidence)
        => _journal?.Append(JournalEvent.Create(kind, actor: "user", evidence: evidence));
}
