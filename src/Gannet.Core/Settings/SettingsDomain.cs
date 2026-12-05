using System;
using System.Collections.Generic;

namespace Gannet.Core.Settings;

// TASK 0.78 (F7 Live Settings): domain types for the global settings surface,
// apply receipts, persisted temporary changes, snapshots and crash-safe markers.

// Where a global option's current value comes from (source chip in the UI).
public enum SettingSource
{
    Default = 0,
    Profile = 1,
    User = 2,
    Locked = 3
}

public sealed record GlobalSettingRow(
    string Option,
    string? Value,          // null = unset (missing key = unset, never the manual default)
    SettingSource Source,
    DateTimeOffset? ReadBackAt);

// Outcome of applying a single option. Mirrors OverrideReceipt's vocabulary
// plus the F7-specific new-downloads / version-gate refusals.
public sealed record SettingApplyReceipt(
    string Option,
    string Intended,
    string? ReadBack,
    string Status,          // applied | applied_normalized | drift_detected | deferred | refused | engine_error
    string Reason,
    DateTimeOffset At,
    long ReadBackMs = 0)
{
    public static SettingApplyReceipt Applied(string option, string intended, string? rb, long ms, DateTimeOffset at, bool normalized)
        => new(option, intended, rb, normalized ? "applied_normalized" : "applied",
            normalized ? "engine normalized the value" : "applied and read back", at, ms);
    public static SettingApplyReceipt Refused(string option, string intended, string reason, DateTimeOffset at)
        => new(option, intended, null, "refused", reason, at);
    public static SettingApplyReceipt Deferred(string option, string intended, string reason, DateTimeOffset at)
        => new(option, intended, null, "deferred", reason, at);
}

// Persisted "try for a while" temporary change.
public sealed record TryStateRow(
    string Key,             // scope:option (e.g. "global:max-overall-download-limit")
    string Scope,           // "global" | "torrent:<id>"
    string? OriginalValue,
    string TempValue,
    DateTimeOffset ExpiresAt,
    string Applier,         // "live" | "restart_resume"
    DateTimeOffset SetAt);

// A snapshot of touched option values, kept for the 15 s keep/revert window.
public sealed record SettingSnapshot(
    string SnapshotId,
    IReadOnlyDictionary<string, string?> Values,   // option -> previous value (null = unset)
    DateTimeOffset CreatedAt,
    string Phase = "pending");                     // pending | kept | reverted | discarded

// Crash-safe marker written (fsync'd) before the first engine call of a batch.
public sealed record ApplyMarker(
    string OperationId,
    string SnapshotId,
    IReadOnlyList<string> OptionsTouched,
    IReadOnlyDictionary<string, string> PerTorrentState,  // reaadm_id -> pending|restarting|restored|failed
    DateTimeOffset StartedAt,
    string Phase)                                          // running | completed | interrupted | failed
{
    public const string PhaseRunning = "running";
    public const string PhaseCompleted = "completed";
    public const string PhaseInterrupted = "interrupted";
    public const string PhaseFailed = "failed";
}

// Result of a batch count preview. The count is an enumeration, never a guess.
public sealed record BatchPreview(
    int LiveGlobalCount,
    int RestartResumeTorrentCount,
    int RestartFreshDeferredCount,
    int AddOnlyCount,
    int LockedSkipped,
    int InflightMagnetsSkipped,
    int PausedSkipped,
    int VersionGateBlocked,
    IReadOnlyList<string> SkippedReasons);
