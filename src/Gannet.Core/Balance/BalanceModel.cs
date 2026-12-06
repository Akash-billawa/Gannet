using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, AD-85-01): configuration and frozen
// vocabularies. Mirrors the 0.84 F25 WatchdogModel.cs style. Per AD-85-01 the
// feature is Gannet-side inference over Observer NARROW keys only; there is no
// pieceAvailability field and no bitfield/getPeers signal (ObserverPollScheduler
// forbids them). SOFT contributor id is "balance.f4".

public enum SignalHealth
{
    Available = 0,
    Unknown = 1,
    Stale = 2
}

// Status vocabulary: Healthy | Degraded | NotMonitoring | Idle. Unknown is never
// Healthy, zero, or "all clear" (§1.4 / R-85-11 / R-85-17).
public enum BalanceStatus
{
    Healthy = 0,
    Degraded = 1,
    NotMonitoring = 2,
    Idle = 3
}

// Exactly the three §2.5 levels. No fourth "warning" level exists.
public enum BalanceLevel
{
    Normal = 0,
    Cautious = 1,
    Restricted = 2
}

// §2.4 swarm quality. Poor engages the ladder; Good releases it stepwise; Mixed
// is the hysteresis deadband and holds the current level (never flaps).
public enum SwarmQuality
{
    Poor = 0,
    Mixed = 1,
    Good = 2
}

// §2.1 configuration. Every field is persisted by BalanceStore (R-85-01/02).
// Invalid values are NEVER clamped: the evaluator goes inert and a Doctor case
// is raised (R-85-07). AD-85-01 removed PieceAvailabilityThreshold entirely.
public sealed record BalanceConfig(
    int Version = 1,
    bool MasterEnabled = true,
    double GoodSeedRatio = 0.20,
    double PoorSeedRatio = 0.05,
    int EngageDwellMs = 10000,
    int ReleaseDwellMs = 60000,
    int CautiousMaxConcurrent = 3,
    int RestrictedMaxConcurrent = 1,
    int StaleHoldMs = 60000,
    int ContributionExpiryMs = 15000)
{
    public static BalanceConfig Default => new();
    public static readonly BalanceConfig Defaults = new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        // Ratios are proportions in [0,1].
        if (GoodSeedRatio < 0 || GoodSeedRatio > 1) errors.Add("good_seed_ratio_out_of_range");
        if (PoorSeedRatio < 0 || PoorSeedRatio > 1) errors.Add("poor_seed_ratio_out_of_range");
        // §2.5 / AD-85-01 ¶6: STRICT ordering so boundary jitter cannot flap.
        if (!(PoorSeedRatio >= 0 && GoodSeedRatio <= 1 && PoorSeedRatio < GoodSeedRatio))
            errors.Add("ratio_order_not_strict");
        if (EngageDwellMs < 0) errors.Add("engage_dwell<0");
        if (ReleaseDwellMs < 0) errors.Add("release_dwell<0");
        if (StaleHoldMs < 0) errors.Add("stale_hold<0");
        if (ContributionExpiryMs < 0) errors.Add("expiry<0");
        if (CautiousMaxConcurrent < 1) errors.Add("cautious_j<1");
        if (RestrictedMaxConcurrent < 1) errors.Add("restricted_j<1");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;

    // All four narrow-key signal groups + the running-row count form the single
    // ladder. Coverage scope travels WITH the status (0.84 D-84-02 precedent).
    public static readonly IReadOnlyList<string> RequiredSignals =
        new[] { "seeders", "connections", "uploadSpeed", "downloadSpeed", "activeTorrents" };
}

// Coverage scope travels with status: which ladders are enabled, which signals
// they require, and which of those are not Available.
public sealed record CoverageScope(
    IReadOnlyList<string> EnabledLadders,
    IReadOnlyList<string> RequiredSignals,
    IReadOnlyList<string> UnknownSignals)
{
    public bool Covers(string ladder) => EnabledLadders.Any(x => string.Equals(x, ladder, StringComparison.OrdinalIgnoreCase));
    public bool Requires(string signal) => RequiredSignals.Any(x => string.Equals(x, signal, StringComparison.OrdinalIgnoreCase));
}

// AD-85-01 §2.4 / §2.5: activeTorrents above this bound is both a poor-quality
// condition and the Restricted-engagement gate (spec §2.5 "activeTorrents > 3").
// Kept as a factual constant so the config defaults remain exactly as frozen.
public static class BalanceFacts
{
    public const int ActiveTorrentsPoorThreshold = 3;
    public const double PoorUploadBalance = 0.10;

    // §1.4 measurement discipline: these are Gannet derivations, never aria2 facts.
    public const string SeedRatioDisclosure =
        "Seed ratio is a Gannet computation over observed narrow-key seeders/connections, not swarm truth.";
    public const string UploadBalanceDisclosure =
        "Upload balance is a Gannet aggregate of uploadSpeed/downloadSpeed narrow keys, not a per-peer guarantee.";
    public const string HonestLimitsDisclosure =
        "Gannet-side inference only: no peer ban, no forced choke, no RTT, no per-torrent writes, no new polling.";
}

// §2.5 timing bound. Components mirror 0.84: poll <= 5s (Observer cadence, B6)
// + engage dwell 10s + C1 debounce 5s + driver <= 1s + apply (~0) => ~21s.
public static class BalanceTiming
{
    public const int ObserverPollMaxMs = 5000;
    public const int EngageDwellMaxMs = 10000;
    public const int C1DebounceMaxMs = 5000;
    public const int DriverMaxMs = 1000;
    public const int ApplyMaxMs = 0;
    public const int EndToEndLatencyBoundMs =
        ObserverPollMaxMs + EngageDwellMaxMs + C1DebounceMaxMs + DriverMaxMs + ApplyMaxMs; // 21000

    public const string EndToEndLatencyBoundDescription =
        "poll<=5s + engage dwell 10s + C1 debounce 5s + driver<=1s + apply(~0) => ~21s end-to-end bound";
}
