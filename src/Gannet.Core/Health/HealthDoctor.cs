using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Health;

// TASK 0.86 (F12, §8, R-86-46): Doctor cases. Each names its test, confidence
// basis and autonomy default; never auto-fixes. Pure data for the Shell Doctor
// panel. Mirrors 0.84 WatchdogDoctor / 0.85 BalanceDoctor.
public sealed record HealthDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class HealthDoctor
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<HealthDoctorCase> Cases = new[]
    {
        new HealthDoctorCase("many_unknown_scores",
            "Fraction of torrents whose score carries Confidence=None", "per-factor signal health + as-of",
            "AskFirst", "Many Unknown scores indicate a degraded Observer; no score is rendered as zero or healthy."),
        new HealthDoctorCase("persistent_stale_snapshots",
            "Snapshot age vs StaleAfterMs across repeated evaluations", "snapshot BuiltAtUtc vs injected now",
            "AskFirst", "A stale snapshot is shown as stale/unknown, never as a fresh number."),
        new HealthDoctorCase("tracker_health_unavailable",
            "Tracker health sample health", "v1 B5 CANNOT: no scrape/announce RPC",
            "AdviseOnly", "Tracker health is Unknown in v1; the factor is retained for v2/F16, never rendered as healthy."),
        new HealthDoctorCase("health_disabled_while_expected",
            "MasterEnabled false with a persisted config", "config flag + store presence",
            "AskFirst", "Health stored but disabled — user may expect badges."),
        new HealthDoctorCase("invalid_config_store",
            "Load/validate health config JSON", "parse + strict weight-sum / threshold ordering validation",
            "AskFirst", "Invalid config leaves health inert; no value is clamped."),
        new HealthDoctorCase("newer_store_version",
            "Store Version > supported", "version field",
            "AskFirst", "Newer store version not understood; health inert.")
    };
}

// §8: centrally registered event kinds so the redaction byte-scan and Shell
// timeline can enumerate them without string duplication.
public static class HealthJournalKinds
{
    public static readonly string[] All =
    {
        "health.score_changed", "health.band_changed", "health.factor_unknown",
        "health.stale", "health.flag_changed", "health.recovered", "health.invalid_store"
    };

    public static bool IsHealthKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

// Builds a §8 journal event with the full required field set:
// ts, event, torrent_id, score, band, confidence, factor, reason, snapshot_age_ms.
// Evidence passes through JournalRedactor in TorrentJournal.Append before disk.
public static class HealthJournal
{
    public static JournalEvent Create(string kind, HealthScoreResult result,
        string? factor = null, string? reason = null, string? flag = null)
    {
        var effectiveFactor = factor ?? (result.UnknownFactors.Count > 0 ? result.UnknownFactors[0] : "");
        return JournalEvent.Create(kind,
            torrentId: result.TorrentId,
            autonomy: "AdviseOnly",
            // Stable, non-secret fields only — the key must never carry raw
            // reason text (which could contain a tracker token or magnet URI).
            idempotencyKey: $"{kind}:{result.TorrentId}:{result.Score}:{result.Band}:{effectiveFactor}:{flag ?? ""}",
            evidence: new
            {
                ts = DateTimeOffset.UtcNow.ToString("O"),
                @event = kind,
                torrent_id = result.TorrentId,
                score = result.HasMeasuredScore ? result.Score : (int?)null,
                band = result.BandDisplay,
                confidence = result.Confidence.ToString(),
                factor = effectiveFactor,
                reason = reason ?? result.Reason,
                snapshot_age_ms = result.AgeMs,
                flag = flag ?? ""
            });
    }
}
