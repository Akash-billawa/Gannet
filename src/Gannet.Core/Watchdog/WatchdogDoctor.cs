using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §8, R-84-55): Doctor cases. Each names its test, confidence
// basis and autonomy default; never auto-fixes payload. Pure data for the Shell
// Doctor panel. Mirrors the 0.83 RuleDoctor shape.
public sealed record WatchdogDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class WatchdogDoctor
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<WatchdogDoctorCase> Cases = new[]
    {
        new WatchdogDoctorCase("required_signal_unavailable",
            "Required signal health on an enabled ladder", "per-signal health + as-of vs staleness bound",
            "AskFirst", "A required signal is Unknown/Stale: protection is Degraded/NotProtecting, never Healthy."),
        new WatchdogDoctorCase("snapshots_stale",
            "Snapshot age vs maxFactAge", "snapshot BuiltAtUtc vs injected now",
            "AskFirst", "Stale core holds the level for StaleHoldMs, then releases with stale_release."),
        new WatchdogDoctorCase("peer_budget_over_subscribed",
            "effectivePeersSum vs ConnectionBudget", "sum of per-torrent effective bt-max-peers (advisory only)",
            "AdviseOnly", "Nominal per-torrent sum exceeds the budget; no brake is applied."),
        new WatchdogDoctorCase("invalid_config_store",
            "Load/validate watchdog config JSON", "parse + §2.1 bounds/factor validation",
            "AskFirst", "Invalid config leaves the watchdog inert; no value is clamped."),
        new WatchdogDoctorCase("disabled_while_expected",
            "MasterEnabled false with a persisted config", "config flag + store presence",
            "AskFirst", "Watchdog stored but disabled — user may expect protection."),
        new WatchdogDoctorCase("resolver_inert",
            "UseCapResolver=false", "ResolverFeatureFlags.UseCapResolver",
            "AdviseOnly", "The SOFT contribution is inert while C1 is off; no fallback direct write."),
        new WatchdogDoctorCase("brake_held_no_pressure",
            "Non-Normal level beyond bounded window without observed pressure", "level dwell counters + observed connections",
            "AskFirst", "A brake held with no pressure may indicate a stuck contribution; release is bounded."),
        new WatchdogDoctorCase("newer_store_version",
            "Store Version > supported", "version field",
            "AskFirst", "Newer store version not understood; watchdog inert.")
    };
}

// §8: centrally registered event kinds so the redaction byte-scan and Shell
// timeline can enumerate them without string duplication.
public static class WatchdogJournalKinds
{
    public static readonly string[] All =
    {
        "watchdog.level_changed", "watchdog.contribution_changed", "watchdog.signal_unknown",
        "watchdog.signal_restored", "watchdog.signal_stale", "watchdog.stale_release", "watchdog.over_subscribed",
        "watchdog.disk_pressure", "watchdog.config_changed", "watchdog.flag_changed", "watchdog.recovered",
        "watchdog.invalid_store"
    };

    public static bool IsWatchdogKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// Builds a §8 journal event with the full required field set. The evidence
// passes through JournalRedactor in TorrentJournal.Append before disk.
public static class WatchdogJournal
{
    public static JournalEvent Create(string kind, WatchdogResult result, WatchdogConfig config,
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
                signal = signal ?? (result.UnknownSignals.Count > 0 ? result.UnknownSignals[0] : "aggregateConnections"),
                signal_health = result.Status.ToString(),
                observed = result.ObservedConnections,
                budget = result.Budget,
                option = option ?? "",
                old = oldValue,
                @new = newValue,
                reason = reason ?? result.Reason,
                snapshot_age_ms = result.SnapshotAgeMs,
                expiry_ms = config.ContributionExpiryMs
            });
}
