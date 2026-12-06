namespace Gannet.Core.Engine;

// TASK 0.65 (v2.0.2): the torrent startup-reconciliation gate must be scoped.
//
// AT-01 / v2.0.1 observation: when downloads.json holds a legacy torrent row
// with no TorrentInfoHash / no PayloadCompleteAtUtc, startup reconciliation
// reports Completed=false. That is a fact about THAT row (it gets quarantined
// on its own row with a diagnostic) - it is not a reason to refuse a brand new
// user-submitted magnet/.torrent. The old gate returned Completed for every
// add, so unrelated new submissions were swallowed forever.
//
// Decision is deliberately a pure function of three facts so it can be pinned
// by unit tests and called from the WPF add seam:
//   recoveryPassFinished       - the startup reconciliation Task has completed
//                                (its per-row verdicts are already applied)
//   engineAvailable            - the torrent engine started and was reachable;
//                                false only for a genuine engine-level failure
//   infoHashCollidesWithActive  - the new add's infohash is still being
//                                recovered by another row (wait, do not race)
public static class TorrentAddRecoveryGate
{
    public enum Decision
    {
        // The startup pass has not finished yet - await it before enqueuing.
        Wait,
        // The pass finished and the engine is usable - enqueue the new add.
        Allow,
        // Engine-level failure (not a quarantined legacy row) - refuse.
        BlockEngineUnavailable
    }

    public static Decision Decide(bool recoveryPassFinished,
        bool engineAvailable, bool infoHashCollidesWithActive)
    {
        if (!recoveryPassFinished) return Decision.Wait;
        if (!engineAvailable) return Decision.BlockEngineUnavailable;
        if (infoHashCollidesWithActive) return Decision.Wait;
        return Decision.Allow;
    }

    // Convenience for UI call sites that only need a yes/no: a per-row
    // quarantine is never a block once the pass is finished.
    public static bool AllowsNewAdd(bool recoveryPassFinished,
        bool engineAvailable, bool infoHashCollidesWithActive = false)
        => Decide(recoveryPassFinished, engineAvailable, infoHashCollidesWithActive)
            == Decision.Allow;
}
