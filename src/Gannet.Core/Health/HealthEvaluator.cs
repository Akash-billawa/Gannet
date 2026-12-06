using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Health;

// TASK 0.86 (F12, §2.3/§2.4): PURE deterministic evaluator.
//   (HealthSnapshot, HealthConfig, now) -> HealthScoreResult
// No I/O, no RPC, no uninjected clock reads, no engine/Gate calls. Mirrors the
// 0.84 BrakeEvaluator / 0.85 BalanceEvaluator shape.
public static class HealthEvaluator
{
    // Starting normalization references. Documented, tunable Gannet references —
    // not aria2 facts. A KNOWN zero is 0 (honest); an UNKNOWN is excluded.
    public const double SeedRatioFull = 0.30;          // 30% of connected peers are seeds => full
    public const double TransferFullBytesPerSec = 64 * 1024.0;
    public const double ConnectionFull = 20.0;        // connected peers => full connection component

    private static readonly string[] BackgroundFactors =
        { HealthFactorNames.Seed, HealthFactorNames.Transfer, HealthFactorNames.Progress, HealthFactorNames.Connection };

    public static HealthScoreResult Evaluate(
        HealthSnapshot snapshot,
        HealthConfig config,
        DateTimeOffset now)
    {
        var ageMs = (int)Math.Max(0, (now - snapshot.BuiltAtUtc).TotalMilliseconds);

        // §2.1 / R-86-21: invalid config => inert, never clamp.
        if (!config.IsValid)
            return Inert(snapshot, config, now, "invalid_config", ageMs);
        if (!config.MasterEnabled)
            return Inert(snapshot, config, now, "master_off", ageMs);

        var seed = NormalizeSeed(snapshot);
        var transfer = NormalizeTransfer(snapshot);
        var tracker = NormalizeTracker(snapshot);      // always null in v1 (B5 CANNOT)
        var progress = NormalizeProgress(snapshot);
        var connection = NormalizeConnection(snapshot);
        var swarmAge = NormalizeSwarmAge(snapshot);    // always null in v1 (B7 CANNOT); weight 0

        var specs = new (string Name, double Weight, double? Value)[]
        {
            (HealthFactorNames.Seed, config.SeedWeight, seed),
            (HealthFactorNames.Transfer, config.TransferWeight, transfer),
            (HealthFactorNames.Tracker, config.TrackerWeight, tracker),
            (HealthFactorNames.Progress, config.ProgressWeight, progress),
            (HealthFactorNames.Connection, config.ConnectionWeight, connection),
            (HealthFactorNames.SwarmAge, 0.0, swarmAge) // context only, never in the numerator
        };

        var factors = new List<HealthFactor>(specs.Length);
        var unknown = new List<string>();
        double numerator = 0;
        double denominator = 0;
        foreach (var (name, weight, value) in specs)
        {
            if (value is null)
            {
                // Unknown is NEVER zero. Excluded from numerator and denominator;
                // it lowers Confidence and is listed explicitly.
                factors.Add(new HealthFactor(name, weight, null, 0));
                unknown.Add(name);
                continue;
            }
            var normalized = Math.Clamp(value.Value, 0.0, 1.0);
            factors.Add(new HealthFactor(name, weight, normalized, weight * normalized));
            numerator += weight * normalized;
            denominator += weight;
        }

        // Available factors are re-weighted by the available weight mass.
        var raw = denominator > 0 ? numerator / denominator * 100.0 : 0.0;
        var score = (int)Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), 0, 100);
        var band = MapBand(score, config);

        var availableCount = specs.Length - unknown.Count;
        var confidence = unknown.Count == 0 ? Confidence.Full
            : availableCount == 0 ? Confidence.None
            : Confidence.Partial;

        // §2.5: a stale core is shown as stale/unknown, never as a fresh number.
        var isStale = snapshot.IsCoreStale(now);
        if (isStale) confidence = Confidence.None;

        var scope = new CoverageScope(BackgroundFactors, BackgroundFactors, unknown);
        var reason = isStale ? "stale"
            : unknown.Count == 0 ? "full"
            : availableCount == 0 ? "all_unknown"
            : "partial_unknown";

        return new HealthScoreResult(
            snapshot.TorrentId, score, band, confidence, factors, now, config.StaleAfterMs,
            reason, ageMs, isStale, unknown, scope);
    }

    // §2.3 deterministic score -> band mapping. Thresholds are inclusive lower
    // bounds, strictly ordered by config validation.
    public static HealthBand MapBand(int score, HealthConfig config)
    {
        if (score >= config.GoodThreshold) return HealthBand.Good;
        if (score >= config.FairThreshold) return HealthBand.Fair;
        if (score >= config.PoorThreshold) return HealthBand.Poor;
        return HealthBand.Critical;
    }

    private static double? NormalizeSeed(HealthSnapshot s)
    {
        var ratio = s.SeedRatio; // null when connections == 0 (R-86-10)
        return ratio is null ? null : Math.Clamp(ratio.Value / SeedRatioFull, 0.0, 1.0);
    }

    private static double? NormalizeTransfer(HealthSnapshot s)
    {
        var bytes = s.TransferBytesPerSec;
        return bytes is null ? null : Math.Clamp(bytes.Value / TransferFullBytesPerSec, 0.0, 1.0);
    }

    private static double? NormalizeTracker(HealthSnapshot s)
    {
        // B5 CANNOT: no scrape RPC / announce result in v1. Retained in the model
        // and ready for F16; an Available sample would normalize to 1/0.
        return s.TrackerAnnounce.CanContribute ? (s.TrackerAnnounce.Value > 0 ? 1.0 : 0.0) : (double?)null;
    }

    private static double? NormalizeProgress(HealthSnapshot s)
    {
        var progress = s.Progress; // null when totalLength == 0 (R-86-15)
        if (progress is null) return null;
        // "not errored": a KNOWN engine error is a real zero, not an Unknown.
        return s.HasEngineError ? 0.0 : Math.Clamp(progress.Value, 0.0, 1.0);
    }

    private static double? NormalizeConnection(HealthSnapshot s)
    {
        if (!s.Connections.CanContribute || !s.Status.CanContribute) return null;
        var statusScore = IsHealthyStatus(s.Status.Value!) ? 1.0 : 0.0;
        var connectionScore = Math.Clamp(s.Connections.Value / ConnectionFull, 0.0, 1.0);
        return 0.6 * statusScore + 0.4 * connectionScore;
    }

    private static bool IsHealthyStatus(string status) => status switch
    {
        "active" => true,
        "complete" => true,
        "seeding" => true,
        _ => false
    };

    private static double? NormalizeSwarmAge(HealthSnapshot s)
    {
        // B7 CANNOT: no Gannet-added timestamp. Context only (weight 0) in v1.
        return s.SwarmAge.CanContribute ? Math.Clamp(s.SwarmAge.Value / 86400.0, 0.0, 1.0) : (double?)null;
    }

    private static HealthScoreResult Inert(HealthSnapshot snapshot, HealthConfig config,
        DateTimeOffset now, string reason, int ageMs)
        => new(
            snapshot.TorrentId, 0, HealthBand.Critical, Confidence.None,
            Array.Empty<HealthFactor>(), now, config.StaleAfterMs, reason, ageMs, false,
            Array.Empty<string>(),
            new CoverageScope(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()));
}
