using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.SwarmRecovery;

// TASK 0.88 (F2, §2.2 / R-88-09..16): pure, deterministic stall evaluator. No
// clock, no RPC, no process state. Stall is a Gannet heuristic over narrow keys;
// Unknown signals degrade to "cannot determine", NEVER to "stalled" (R-88-16).
public static class SwarmRecoveryEvaluator
{
    public static StallEvaluation Evaluate(
        StallSnapshot snapshot,
        SwarmRecoveryConfig config,
        RecoveryProgressState state,
        DateTimeOffset now)
    {
        var sub = new List<string>();
        if (snapshot.NumSeeders == 0) sub.Add("numSeeders=0");
        if (snapshot.Connections == 0) sub.Add("connections=0");

        // Engine down or a missing required narrow key => cannot determine.
        if (!snapshot.EngineRunning)
            return Cannot(snapshot, "engine-not-running", sub);
        if (snapshot.Status is null || snapshot.CompletedLength is null || snapshot.DownloadSpeed is null)
            return Cannot(snapshot, "insufficient-narrow-signals", sub);

        // Only active/downloading, non-complete torrents are candidates (R-88-14).
        if (snapshot.IsComplete || snapshot.Status.Equals("complete", StringComparison.OrdinalIgnoreCase)
            || snapshot.Status.Equals("seeding", StringComparison.OrdinalIgnoreCase))
            return new StallEvaluation(snapshot.TorrentId, true, false, "not-a-candidate",
                sub, DeterminePrivacy(snapshot), now);

        var active = snapshot.Status.Equals("active", StringComparison.OrdinalIgnoreCase)
            || snapshot.Status.Equals("downloading", StringComparison.OrdinalIgnoreCase);
        if (!active)
            return new StallEvaluation(snapshot.TorrentId, true, false, "not-active",
                sub, DeterminePrivacy(snapshot), now);

        var privacy = DeterminePrivacy(snapshot);
        var completed = snapshot.CompletedLength.Value;
        var speed = snapshot.DownloadSpeed.Value;

        // First evaluation establishes the progress baseline; no stall asserted.
        if (state.LastCompletedLength is null || state.LastProgressUtc is null)
            return new StallEvaluation(snapshot.TorrentId, true, false, "baseline-established",
                sub, privacy, now);

        // Progress advanced => reset the low-speed timer, not stalled.
        if (completed > state.LastCompletedLength.Value)
            return new StallEvaluation(snapshot.TorrentId, true, false, "progress-advancing",
                sub, privacy, now);

        // No progress within the window AND low speed sustained for the dwell.
        var noProgressFor = now - state.LastProgressUtc.Value;
        if (noProgressFor.TotalMilliseconds < config.ProgressWindowMs)
            return new StallEvaluation(snapshot.TorrentId, true, false, "within-progress-window",
                sub, privacy, now);

        var lowSince = state.FirstLowSpeedUtc ?? now;
        var lowFor = now - lowSince;
        if (speed >= config.StallSpeedThresholdBps)
            return new StallEvaluation(snapshot.TorrentId, true, false, "speed-above-threshold",
                sub, privacy, now);
        if (lowFor.TotalMilliseconds < config.StallDwellMs)
            return new StallEvaluation(snapshot.TorrentId, true, false, "dwell-not-satisfied",
                sub, privacy, now);

        return new StallEvaluation(snapshot.TorrentId, true, true, "stall-heuristic-confirmed",
            sub, privacy, now);
    }

    // Privacy is supplied by the host as a domain tri-state carried on the
    // snapshot via a companion function; this overload accepts it explicitly
    // so the evaluator stays pure (R-88-17/21).
    public static StallEvaluation Evaluate(
        StallSnapshot snapshot,
        SwarmRecoveryConfig config,
        RecoveryProgressState state,
        TorrentPrivacy privacy,
        DateTimeOffset now)
    {
        var baseResult = Evaluate(snapshot, config, state, now);
        return baseResult with { Privacy = privacy };
    }

    private static TorrentPrivacy DeterminePrivacy(StallSnapshot _) => TorrentPrivacy.Unknown;

    private static StallEvaluation Cannot(StallSnapshot s, string reason, IReadOnlyList<string> sub)
        => new(s.TorrentId, false, false, reason, sub, TorrentPrivacy.Unknown, s.AsOfUtc);

    // Recovery eligibility: Private and Unknown fail safe (AD-88-04 / R-88-18/19/21).
    public static bool MayAutoRecover(StallEvaluation evaluation, SwarmRecoveryConfig config)
        => config.MasterEnabled && config.IsValid && evaluation.CanDetermine && evaluation.IsStalled
            && config.EnableTrackerSubstitution
            && evaluation.Privacy == TorrentPrivacy.Public;

    public static RecoveryAction NextAction(RecoveryProgressState state, SwarmRecoveryConfig config)
        => state.RecoveryAttempts >= config.MaxRecoveryAttempts
            ? RecoveryAction.CircuitBreak
            : RecoveryAction.SubstituteTrackers;

    // The v1 ladder never includes PEX/LSD (AD-88-01).
    public static bool IsPexLsdAdvisoryOnly(RecoveryAction action)
        => action is RecoveryAction.SubstituteTrackers or RecoveryAction.CircuitBreak;
}
