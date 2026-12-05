using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Journal;

// TASK 0.73: resolver event kinds, centrally registered so the Shell Timeline
// and the redaction byte-scan can enumerate them without string duplication.
// TASK 0.77: queue event kinds, centrally registered.
public static class QueueJournalKinds
{
    public static readonly string[] All = { "queue.added", "queue.position.changed", "queue.position.preserved",
        "queue.position.reset", "queue.pinned", "queue.unpinned", "queue.reordered", "queue.reconciled",
        "queue.drift_detected", "position.restored", "queue.reconcile_failed", "queue.capability" };
    public static bool IsQueueKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// TASK 0.76: doctor event kinds, centrally registered.
public static class DoctorJournalKinds
{
    public static readonly string[] All = { "doctor.evaluated", "doctor.one_test_run" };
    public static bool IsDoctorKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// TASK 0.75: linter event kinds, centrally registered.
public static class LinterJournalKinds
{
    public static readonly string[] All = { "linter.run", "linter.finding", "linter.dismissed" };
    public static bool IsLinterKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// TASK 0.74: override/setting event kinds, centrally registered.
public static class OverrideJournalKinds
{
    public static readonly string[] All =
    {
        "override.set", "override.unset", "override.locked", "override.unlocked",
        "override.apply_deferred", "override.reverted", "override.value_rejected",
        "override.warning", "override.drift_suggested", "settings.applied",
        "settings.drift", "override.capability", "override.task"
    };

    public static bool IsOverrideKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// TASK 0.78 (F7 Live Settings): every settings event kind, centrally
// registered so the redaction byte-scan and the export can enumerate them.
public static class SettingsJournalKinds
{
    public static readonly string[] All =
    {
        "settings.global_applied", "settings.restart_resume", "settings.batch_started",
        "settings.batch_completed", "settings.batch_partial", "settings.try_reverted",
        "settings.snapshot_created", "settings.snapshot_discarded", "settings.rollback_requested",
        "settings.rollback_completed", "settings.apply_refused", "settings.apply_resumed",
        "settings.apply_rolled_back", "settings.apply_recovered", "settings.capability",
        "settings.task", "settings.next_add_applied",
        "settings.profile_switched", "settings.profile_switch_refused", "settings.profile_imported",
        "settings.profile_exported", "settings.profile_skipped_locked", "settings.profile_skipped_override",
        "settings.profile_skipped_inflight", "settings.profile_recovered", "settings.profile_builtin_updated",
        "settings.profile_partial_rollback", "settings.profile_capability", "settings.profile_task",
        "seed.goal_set", "seed.goal_met", "seed.paused", "seed.resumed", "seed.stopped",
        "seed.unlimited_warning", "seed.private_preset_prompted", "seed.capability", "seed.task",
        "caps.contributor_registered", "caps.contributor_updated", "caps.contributor_unregistered",
        "caps.computed", "caps.debounce_hold", "caps.applied", "caps.floor_applied",
        "caps.default_applied", "caps.reconciled", "caps.contributor_rejected",
        "caps.ignored_contributor", "caps.capability", "caps.task", "caps.floor_applied_min1",
        "settings.profile_skipped_cap_resolver"
    };
    public static bool IsSettingsKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

public static class ResolverJournalKinds
{
    public static readonly string[] All =
    {
        "metadata.resolved", "metadata.timeout", "metadata.cache_failed",
        "metadata.cache_repaired", "metadata.evicted", "metadata.file_cleaned",
        "released", "gate.decision", "position.restore_deferred",
        "scan.skipped", "resolver.capability", "resolver.task", "parked", "gid_history",
        "metadata.cache_failed_user_override"
    };

    public static bool IsResolverKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// TASK 0.72 (Phase A): append-only journal event, schema v1. Every field is
// JSON-serialisable and redaction-safe by construction (evidence is a JSON
// string that passes through JournalRedactor before it is ever persisted).
public sealed class JournalEvent
{
    public string event_id { get; set; } = string.Empty;       // ULID
    public int schema_version { get; set; } = 1;
    public string ts_utc { get; set; } = string.Empty;          // ISO-8601 UTC monotonic
    public string? torrent_id { get; set; }                      // reaadm_id (identity map)
    public string? gid { get; set; }
    public string kind { get; set; } = string.Empty;
    public string actor { get; set; } = "system";               // system | user | observer | engine
    public string autonomy { get; set; } = "AdviseOnly";        // TorrentAutonomyLevel name
    public string evidence_json { get; set; } = "{}";
    public string? undo_ref { get; set; }
    public string? idempotency_key { get; set; }

    // ULID: 26-char, lexicographically sortable, monotonic within a ms.
    private static long _lastMs;
    private static ulong _entropyCounter;
    private static readonly object UlidGate = new();

    public static string NewUlid()
    {
        const string alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        lock (UlidGate)
        {
            var t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (t > _lastMs) { _lastMs = t; _entropyCounter = 0; }
            else { t = _lastMs; _entropyCounter++; }
            var chars = new char[26];
            var v = t;
            for (var i = 9; i >= 0; i--) { chars[i] = alphabet[(int)(v & 31)]; v >>= 5; }
            // Monotonic entropy: the counter occupies the HIGH entropy chars
            // (leftmost after the timestamp) so same-millisecond ULIDs always
            // increase lexicographically; randomness fills the low chars only.
            var entropy = ((ulong)(_entropyCounter & 0xFFFFF) << 44)
                          | ((ulong)(uint)Random.Shared.Next() & 0xFFFFFFFFFFUL);
            // Fill low 13 entropy chars (indices 25..13) from the 64-bit value;
            // top 3 entropy chars (12,11,10) are zero padding.
            for (var i = 25; i >= 13; i--) { chars[i] = alphabet[(int)(entropy & 31)]; entropy >>= 5; }
            for (var i = 12; i >= 10; i--) chars[i] = '0';
            return new string(chars);
        }
    }

    public static JournalEvent Create(string kind, string? torrentId = null, string? gid = null,
        string actor = "system", string autonomy = "AdviseOnly", object? evidence = null,
        string? idempotencyKey = null, string? undoRef = null, DateTimeOffset? ts = null)
    {
        var e = new JournalEvent
        {
            event_id = NewUlid(),
            ts_utc = (ts ?? DateTimeOffset.UtcNow).ToString("O"),
            torrent_id = torrentId,
            gid = gid,
            kind = kind,
            actor = actor,
            autonomy = autonomy,
            idempotency_key = idempotencyKey,
            undo_ref = undoRef
        };
        if (evidence is not null)
            e.evidence_json = JsonSerializer.Serialize(evidence, JsonOpts);
        return e;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
