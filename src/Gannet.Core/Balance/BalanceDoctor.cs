using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Balance;

// TASK 0.85 (§8, R-85-53): Doctor cases. Each names its test, confidence basis
// and autonomy default; never auto-fixes payload. Pure data for the Shell Doctor
// panel. Mirrors the 0.84 WatchdogDoctor shape.
public sealed record BalanceDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class BalanceDoctor
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<BalanceDoctorCase> Cases = new[]
    {
        new BalanceDoctorCase("required_signal_unavailable",
            "Required narrow-key signal health on the balance ladder", "per-signal health + as-of vs signal age",
            "AskFirst", "A required signal is Unknown/Stale: status is Degraded/NotMonitoring, never Healthy."),
        new BalanceDoctorCase("snapshots_stale",
            "Snapshot age vs maxFactAge", "snapshot BuiltAtUtc vs injected now",
            "AskFirst", "A stale core holds the level for StaleHoldMs, then releases with stale_release."),
        new BalanceDoctorCase("swarm_quality_poor",
            "Derived seedRatio / uploadBalance / activeTorrents vs thresholds", "Gannet derivations over Observer narrow keys",
            "AdviseOnly", "Poor swarm quality lowers -j only; no per-torrent option is written."),
        new BalanceDoctorCase("invalid_config_store",
            "Load/validate balance config JSON", "parse + §2.1 bounds/ratio validation",
            "AskFirst", "Invalid config leaves the controller inert; no value is clamped."),
        new BalanceDoctorCase("disabled_while_expected",
            "MasterEnabled false with a persisted config", "config flag + store presence",
            "AskFirst", "Controller stored but disabled — user may expect monitoring."),
        new BalanceDoctorCase("resolver_inert",
            "UseCapResolver=false", "ResolverFeatureFlags.UseCapResolver",
            "AdviseOnly", "The SOFT contribution is inert while C1 is off; no fallback direct write."),
        new BalanceDoctorCase("restriction_held_no_pressure",
            "Non-Normal level beyond bounded window without observed poor quality", "level dwell counters + derived metrics",
            "AskFirst", "A restriction held with no poor quality may indicate a stuck contribution; release is bounded."),
        new BalanceDoctorCase("newer_store_version",
            "Store Version > supported", "version field",
            "AskFirst", "Newer store version not understood; controller inert.")
    };
}

// §8: centrally registered event kinds so the redaction byte-scan and Shell
// timeline can enumerate them without string duplication. signal_restored is
// included per AD-84-02 ¶4 / E-84-09 (full audit trail of regained coverage).
public static class BalanceJournalKinds
{
    public static readonly string[] All =
    {
        "balance.level_changed", "balance.contribution_changed", "balance.signal_unknown",
        "balance.signal_restored", "balance.signal_stale", "balance.stale_release",
        "balance.config_changed", "balance.flag_changed", "balance.recovered",
        "balance.invalid_store"
    };

    public static bool IsBalanceKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// Builds a §8 journal event with the full required field set. Evidence passes
// through JournalRedactor in TorrentJournal.Append before disk.
public static class BalanceJournal
{
    public static JournalEvent Create(string kind, BalanceResult result, BalanceConfig config,
        string? signal = null, string? option = null, long oldValue = 0, long newValue = 0,
        string? reason = null)
        => JournalEvent.Create(kind,
            autonomy: "AdviseOnly",
            idempotencyKey: $"{kind}:{result.Level}:{reason ?? result.Reason}",
            evidence: new
            {
                ts = DateTimeOffset.UtcNow.ToString("O"),
                @event = kind,
                level_from = result.NextState.Level.ToString(),
                level_to = result.Level.ToString(),
                signal = signal ?? (result.UnknownSignals.Count > 0 ? result.UnknownSignals[0] : "seeders"),
                signal_health = result.Status.ToString(),
                observed = result.ObservedActiveTorrents,
                threshold = BalanceFacts.ActiveTorrentsPoorThreshold,
                option = option ?? "",
                old = oldValue,
                @new = newValue,
                reason = reason ?? result.Reason,
                snapshot_age_ms = result.SnapshotAgeMs,
                expiry_ms = config.ContributionExpiryMs
            });
}
