using System;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.71 (authoritative spec) - additional pins for the P0 review findings
// R5/R6/R7: lane isolation (F5/F10/F20/F22), the exact 6-option live changeOption
// whitelist, and the Observer/Journal sizing budget.
public sealed class TorrentSharedVocabularyAndGateTests
{
    [Fact]
    public void LaneIsolation_HoldingVolD_DoesNotPauseVolC()
    {
        var mgr = new TorrentLaneManager();
        mgr.Register(new TorrentQueueLane("vol-d", "Volume D", "D:\\vols\\d", 4, TorrentHoldReason.None));
        mgr.Register(new TorrentQueueLane("vol-c", "Volume C", "C:\\vols\\c", 4, TorrentHoldReason.None));

        // F20 low-disk guard pauses vol-d only.
        mgr.HoldLane("vol-d", TorrentHoldReason.LowDiskReserve);
        Assert.True(mgr.IsLanePaused("vol-d"));
        Assert.False(mgr.IsLanePaused("vol-c")); // vol-c keeps admitting jobs

        // F22 disk-full adds a second hold; releasing only low-disk keeps it paused.
        mgr.HoldLane("vol-d", TorrentHoldReason.DiskFullError);
        mgr.ReleaseLane("vol-d", TorrentHoldReason.LowDiskReserve);
        Assert.True(mgr.IsLanePaused("vol-d"));
        Assert.False(mgr.IsLanePaused("vol-c"));
        mgr.ReleaseLane("vol-d", TorrentHoldReason.DiskFullError);
        Assert.False(mgr.IsLanePaused("vol-d"));
    }

    [Fact]
    public void LivePerTorrentOptions_IsExactSixOptionWhitelist()
    {
        var expected = new[]
        {
            "bt-max-peers", "bt-request-peer-speed-limit", "bt-remove-unselected-file",
            "force-save", "max-download-limit", "max-upload-limit"
        };
        Assert.Equal(6, TorrentObserverSizingBudget.LivePerTorrentOptions.Count);
        foreach (var key in expected)
            Assert.Contains(key, TorrentObserverSizingBudget.LivePerTorrentOptions);

        // Rejects restart- / add-time-only options.
        Assert.False(TorrentObserverSizingBudget.IsLivePerTorrentOption("disk-cache"));
        Assert.False(TorrentObserverSizingBudget.IsLivePerTorrentOption("follow-torrent"));
        Assert.False(TorrentObserverSizingBudget.IsLivePerTorrentOption(""));
        Assert.True(TorrentObserverSizingBudget.IsLivePerTorrentOption("max-upload-limit"));
    }

    [Fact]
    public void ObserverSizingBudget_PollingAndJournalNumbers()
    {
        Assert.Equal(1500, TorrentObserverSizingBudget.ActivePollIntervalMs);
        Assert.Equal(5000, TorrentObserverSizingBudget.IdlePollIntervalMs);
        Assert.Equal(65_536, TorrentObserverSizingBudget.MaxJournalBytesPerTorrentPerDay);
        Assert.Equal(50L * 1024 * 1024, TorrentObserverSizingBudget.MaxJournalDatabaseBytes);
        Assert.Equal(7, TorrentObserverSizingBudget.ThinAfterDays);
        Assert.Equal(30, TorrentObserverSizingBudget.RetainSummaryDays);
    }

    [Theory]
    [InlineData(TorrentHoldReason.Scan, TorrentOperationalPosture.NeedsAttention)]
    [InlineData(TorrentHoldReason.LowDiskReserve, TorrentOperationalPosture.Parked)]
    [InlineData(TorrentHoldReason.DiskFullError, TorrentOperationalPosture.NeedsAttention)]
    [InlineData(TorrentHoldReason.VpnAdapterDown, TorrentOperationalPosture.NeedsAttention)]
    [InlineData(TorrentHoldReason.QueueSlotWait, TorrentOperationalPosture.Parked)]
    [InlineData(TorrentHoldReason.DoctorQuarantine, TorrentOperationalPosture.NeedsAttention)]
    [InlineData(TorrentHoldReason.GateCooldown, TorrentOperationalPosture.Parked)]
    public void R1_HoldReasonsClassifyIntoParkedVsNeedsAttention(TorrentHoldReason reason, TorrentOperationalPosture expected)
        => Assert.Equal(expected, TorrentPostureClassifier.Classify(TorrentLifecycleState.Paused, reason));
}
