using System;
using System.Collections.Generic;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.71 (P0 Review blockers R1/R2/R3, W1/W6): pins the shared-system
// foundation - canonical 14-value hold reasons, posture classifier, lane
// manager, gate policy and the observer/build-order contracts.
public sealed class TorrentSharedFoundationTests
{
    // ---- R1: canonical 14-value hold-reason enum --------------------------

    [Fact]
    public void HoldReason_HasAll14CanonicalValues()
    {
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Equal(0, (int)TorrentHoldReason.None);
        Assert.Equal(9, (int)TorrentHoldReason.Scan);
        Assert.Equal(13, (int)TorrentHoldReason.GateCooldown);
    }

    [Fact]
    public void HoldReason_R1Additions_ArePresent()
    {
        Assert.True(Enum.IsDefined(typeof(TorrentHoldReason), TorrentHoldReason.Scan));
        Assert.True(Enum.IsDefined(typeof(TorrentHoldReason), TorrentHoldReason.LowDiskReserve));
        Assert.True(Enum.IsDefined(typeof(TorrentHoldReason), TorrentHoldReason.DiskFullError));
        Assert.True(Enum.IsDefined(typeof(TorrentHoldReason), TorrentHoldReason.VpnAdapterDown));
    }

    // ---- R1: posture classifier (Parked vs NeedsAttention) ----------------

    [Theory]
    [InlineData(TorrentHoldReason.QueueSlotWait)]
    [InlineData(TorrentHoldReason.ScheduleHold)]
    [InlineData(TorrentHoldReason.LowDiskReserve)]
    [InlineData(TorrentHoldReason.ResourceBudgetHold)]
    [InlineData(TorrentHoldReason.MetadataProbeWait)]
    [InlineData(TorrentHoldReason.TrackerFailureBackoff)]
    [InlineData(TorrentHoldReason.IntegrityVerifyPending)]
    [InlineData(TorrentHoldReason.GateCooldown)]
    public void AutomaticRecoverableHolds_ClassifyAsParked(TorrentHoldReason reason)
        => Assert.Equal(TorrentOperationalPosture.Parked,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Paused, reason));

    [Theory]
    [InlineData(TorrentHoldReason.DiskFullError)]
    [InlineData(TorrentHoldReason.VpnAdapterDown)]
    [InlineData(TorrentHoldReason.DoctorQuarantine)]
    [InlineData(TorrentHoldReason.Scan)]
    public void InterventionHolds_ClassifyAsNeedsAttention(TorrentHoldReason reason)
        => Assert.Equal(TorrentOperationalPosture.NeedsAttention,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Paused, reason));

    [Fact]
    public void ExplicitUserIntervention_ForcesNeedsAttention()
        => Assert.Equal(TorrentOperationalPosture.NeedsAttention,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Paused,
                TorrentHoldReason.LowDiskReserve, requiresUserIntervention: true));

    [Fact]
    public void UserPaused_ClassifiesAsPausedByUser()
        => Assert.Equal(TorrentOperationalPosture.PausedByUser,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Paused, TorrentHoldReason.UserPaused));

    [Fact]
    public void SeedingFlag_ClassifiesAsSeeding()
        => Assert.Equal(TorrentOperationalPosture.Seeding,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Running, TorrentHoldReason.None, isSeeding: true));

    [Fact]
    public void TerminalStates_ClassifyDirectly()
    {
        Assert.Equal(TorrentOperationalPosture.Completed,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Completed, TorrentHoldReason.None));
        Assert.Equal(TorrentOperationalPosture.Error,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Error, TorrentHoldReason.None));
        Assert.Equal(TorrentOperationalPosture.Stalled,
            TorrentPostureClassifier.Classify(TorrentLifecycleState.Stalled, TorrentHoldReason.None));
    }

    // ---- R1: lane manager --------------------------------------------------

    [Fact]
    public void Lane_IsPausedDerivedFromHoldReason()
    {
        var lane = new TorrentQueueLane("vol-a", "Volume A", "D:\\vols\\a", 4, TorrentHoldReason.None);
        Assert.False(lane.IsLanePaused);
        Assert.True(lane.WithHold(TorrentHoldReason.LowDiskReserve).IsLanePaused);
    }

    [Fact]
    public void LaneManager_HoldAndRelease_IsDeterministic()
    {
        var mgr = new TorrentLaneManager();
        mgr.Register(new TorrentQueueLane("vol-a", "A", "D:\\a", 4, TorrentHoldReason.None));
        Assert.False(mgr.IsLanePaused("vol-a"));

        mgr.HoldLane("vol-a", TorrentHoldReason.LowDiskReserve);
        Assert.True(mgr.IsLanePaused("vol-a"));
        mgr.ReleaseLane("vol-a", TorrentHoldReason.LowDiskReserve);
        Assert.False(mgr.IsLanePaused("vol-a"));
    }

    [Fact]
    public void LaneManager_MultipleHolds_RequireAllReleased()
    {
        var mgr = new TorrentLaneManager();
        mgr.HoldLane("vol-b", TorrentHoldReason.LowDiskReserve);
        mgr.HoldLane("vol-b", TorrentHoldReason.DiskFullError);
        mgr.ReleaseLane("vol-b", TorrentHoldReason.LowDiskReserve);
        Assert.True(mgr.IsLanePaused("vol-b"));
        mgr.ReleaseLane("vol-b", TorrentHoldReason.DiskFullError);
        Assert.False(mgr.IsLanePaused("vol-b"));
    }

    // ---- Section 4 / R3: Gate policy --------------------------------------

    [Fact]
    public void PayloadDeletion_IsUnconditionallyForbidden()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        var gate = new TorrentActionGatePolicy();
        var d = gate.Evaluate(TorrentAutonomyLevel.Automatic, false, true, DateTimeOffset.UtcNow, null, 0, null);
        Assert.False(d.Allowed);
        Assert.Equal("payload-deletion-forbidden", d.Reason);
    }

    [Fact]
    public void PrivateTorrent_DowngradesAutomaticToAskFirst()
    {
        Assert.Equal(TorrentAutonomyLevel.AskFirst,
            TorrentActionGatePolicy.EffectiveLevel(TorrentAutonomyLevel.Automatic, isPrivateTorrent: true));
        Assert.False(TorrentActionGatePolicy.CanAttemptAutomatic(TorrentAutonomyLevel.Automatic, true));
        Assert.True(TorrentActionGatePolicy.CanAttemptAutomatic(TorrentAutonomyLevel.Automatic, false));
    }

    [Fact]
    public void Gate_AllowsFirstAutomaticAction()
    {
        var gate = new TorrentActionGatePolicy();
        var d = gate.Evaluate(TorrentAutonomyLevel.Automatic, false, false, DateTimeOffset.UtcNow, null, 0, null);
        Assert.True(d.Allowed);
        Assert.Equal("allowed", d.Reason);
    }

    [Fact]
    public void Gate_CooldownBlocksSecondActionWithin300s()
    {
        var gate = new TorrentActionGatePolicy();
        var now = DateTimeOffset.UtcNow;
        var d = gate.Evaluate(TorrentAutonomyLevel.Automatic, false, false, now,
            lastAutomaticActionUtc: now.AddSeconds(-120), 0, null);
        Assert.False(d.Allowed);
        Assert.Equal("cooldown-active", d.Reason);
    }

    [Fact]
    public void Gate_DailyCapBlocksAction7()
    {
        var gate = new TorrentActionGatePolicy();
        var d = gate.Evaluate(TorrentAutonomyLevel.Automatic, false, false, DateTimeOffset.UtcNow,
            null, TorrentActionGatePolicy.DefaultMaxAutomaticActionsPerDay, null);
        Assert.False(d.Allowed);
        Assert.Equal("daily-cap-exhausted", d.Reason);
    }

    [Fact]
    public void Gate_FlapGuardTripsCircuitBreaker()
    {
        var gate = new TorrentActionGatePolicy();
        var now = DateTimeOffset.UtcNow;
        var flaps = new List<DateTimeOffset>
        {
            now.AddSeconds(-100), now.AddSeconds(-200), now.AddSeconds(-300)
        };
        var d = gate.Evaluate(TorrentAutonomyLevel.Automatic, false, false, now, null, 0, flaps);
        Assert.False(d.Allowed);
        Assert.Equal("circuit-breaker-flap", d.Reason);
        Assert.Equal(TorrentOperationalPosture.NeedsAttention, d.Posture);
    }

    // ---- R2 / R3: contracts ------------------------------------------------

    [Fact]
    public void BuildOrder_Has7Phases()
    {
        Assert.Equal(7, TorrentBuildOrder.Phases.Count);
        Assert.Equal("Shared System (Observer, Journal, HoldReason, Gate)", TorrentBuildOrder.Phases[0].Name);
        Assert.Equal("End-to-End Verification", TorrentBuildOrder.Phases[6].Name);
    }

    [Fact]
    public void ObserverContract_PollingAndLiveOptions()
    {
        Assert.Equal(1500, TorrentObserverContract.ActivePollMilliseconds);
        Assert.Equal(5000, TorrentObserverContract.IdlePollMilliseconds);
        Assert.Equal(6, TorrentObserverContract.LivePerTorrentOptions.Count);
        Assert.Contains("max-download-limit", TorrentObserverContract.LivePerTorrentOptions);
        Assert.Contains("log-level", TorrentObserverContract.LiveGlobalOptions);
        Assert.DoesNotContain("disk-cache", TorrentObserverContract.LiveGlobalOptions);
        Assert.True(TorrentObserverContract.StopsEngineOnExit);
    }

    [Fact]
    public void Vocabulary_DefinesTheFourP0Terms()
    {
        var names = new HashSet<string>(System.Linq.Enumerable.Select(TorrentVocabulary.Terms, t => t.Name));
        Assert.Contains("Lane", names);
        Assert.Contains("Parked", names);
        Assert.Contains("NeedsAttention", names);
        Assert.Contains("Scan", names);
    }

    [Fact]
    public void QuotaPolicy_BudgetGuard()
    {
        Assert.True(TorrentQuotaPolicy.IsBudgetExceeded(200, 200));
        Assert.False(TorrentQuotaPolicy.IsBudgetExceeded(199, 200));
        Assert.False(TorrentQuotaPolicy.IsBudgetExceeded(500, 0)); // unlimited
    }
}
