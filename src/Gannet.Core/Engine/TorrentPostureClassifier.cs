using System;
using System.Collections.Generic;

namespace Gannet.Core.Engine;

// R1/W1 (P0 Review blocker): pure classifier that maps a hold reason + lifecycle
// state into the previously-undefined TorrentOperationalPosture. Automatic,
// recoverable guards become Parked; user-decision/security/hardware guards
// become NeedsAttention. No process/settings reads - fully unit-testable.
public static class TorrentPostureClassifier
{
    // Holds that clear on their own, without any user action.
    private static readonly HashSet<TorrentHoldReason> AutomaticRecoverable = new()
    {
        TorrentHoldReason.QueueSlotWait,
        TorrentHoldReason.ScheduleHold,
        TorrentHoldReason.LowDiskReserve,
        TorrentHoldReason.ResourceBudgetHold,
        TorrentHoldReason.MetadataProbeWait,
        TorrentHoldReason.TrackerFailureBackoff,
        TorrentHoldReason.IntegrityVerifyPending,
        TorrentHoldReason.GateCooldown
    };

    // Holds that require a human decision or a hardware/security intervention.
    private static readonly HashSet<TorrentHoldReason> NeedsIntervention = new()
    {
        TorrentHoldReason.DiskFullError,
        TorrentHoldReason.VpnAdapterDown,
        TorrentHoldReason.DoctorQuarantine
    };

    public static bool IsAutomaticRecoverable(TorrentHoldReason reason) => AutomaticRecoverable.Contains(reason);

    public static bool RequiresUserIntervention(TorrentHoldReason reason, bool explicitUserIntervention = false)
        => explicitUserIntervention || NeedsIntervention.Contains(reason)
           || reason == TorrentHoldReason.Scan; // Scan escalates when flagged

    public static TorrentOperationalPosture Classify(
        TorrentLifecycleState state,
        TorrentHoldReason holdReason,
        bool isSeeding = false,
        bool requiresUserIntervention = false)
    {
        // Completed / Error / Stalled are terminal-ish states; explicit overrides win.
        if (state == TorrentLifecycleState.Completed) return TorrentOperationalPosture.Completed;
        if (state == TorrentLifecycleState.Error) return TorrentOperationalPosture.Error;
        if (state == TorrentLifecycleState.Stalled) return TorrentOperationalPosture.Stalled;
        if (state == TorrentLifecycleState.Cancelled) return TorrentOperationalPosture.Completed;

        if (isSeeding || state == TorrentLifecycleState.Seeding) return TorrentOperationalPosture.Seeding;

        if (state == TorrentLifecycleState.Queued) return TorrentOperationalPosture.Queued;
        if (state == TorrentLifecycleState.Probing) return TorrentOperationalPosture.ProbingMetadata;

        if (state == TorrentLifecycleState.Paused)
        {
            if (holdReason == TorrentHoldReason.UserPaused) return TorrentOperationalPosture.PausedByUser;
            if (RequiresUserIntervention(holdReason, requiresUserIntervention)) return TorrentOperationalPosture.NeedsAttention;
            if (AutomaticRecoverable.Contains(holdReason)) return TorrentOperationalPosture.Parked;
            if (holdReason != TorrentHoldReason.None) return TorrentOperationalPosture.NeedsAttention;
            return TorrentOperationalPosture.PausedByUser;
        }

        // Running with a hold reason can still be parked/attention while the
        // engine unwinds the last action.
        if (state == TorrentLifecycleState.Running && holdReason != TorrentHoldReason.None)
            return RequiresUserIntervention(holdReason, requiresUserIntervention)
                ? TorrentOperationalPosture.NeedsAttention
                : TorrentOperationalPosture.Parked;

        return TorrentOperationalPosture.Downloading;
    }
}
