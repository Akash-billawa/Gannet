using System;
using System.Collections.Generic;

namespace Gannet.Core.VpnGuard;

// TASK 0.89 (F23, §2.3 / R-89-18..24): pure adapter-state evaluator. Enumeration
// failure => Unknown => fails safe as Unbound; never asserts Bound on Unknown.
public static class VpnGuardEvaluator
{
    public static VpnEvaluation Evaluate(AdapterObservation observation, DateTimeOffset now)
    {
        if (!observation.EnumerationSucceeded)
            return new VpnEvaluation(observation.AdapterId, AdapterState.Unknown, false,
                "enumeration-failed", false, now);
        if (string.IsNullOrWhiteSpace(observation.AdapterId))
            return new VpnEvaluation(observation.AdapterId, AdapterState.Unknown, false,
                "no-adapter-observation", false, now);
        if (!observation.GuidMatches || !observation.IsUp)
            return new VpnEvaluation(observation.AdapterId, AdapterState.Unbound, true,
                "adapter-down-or-mismatch", true, now);
        return new VpnEvaluation(observation.AdapterId, AdapterState.Bound, true,
            "adapter-up-and-bound", true, now);
    }

    // Fail-safe: Unknown is treated as Unbound for every decision (R-89-24/26/62).
    public static AdapterState FailSafe(AdapterState state)
        => state == AdapterState.Unknown ? AdapterState.Unbound : state;

    public static bool MayPause(VpnEvaluation evaluation, VpnGuardConfig config)
        => config.MasterEnabled && config.IsValid && config.AutoPauseOnLoss
            && FailSafe(evaluation.State) == AdapterState.Unbound;

    public static bool MayResume(VpnEvaluation evaluation, VpnGuardConfig config)
        => config.MasterEnabled && config.IsValid && config.AutoResumeOnRestore
            && evaluation.CanDetermine && evaluation.State == AdapterState.Bound;

    public static bool MayRestart(VpnGuardConfig config)
        => config.MasterEnabled && config.IsValid;
}
