using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

public class SegmentSchedulerTests
{
    [Fact]
    public void Segmentation_IsDisabled_WithoutRangesOrSmallFilesOrThrottle()
    {
        Assert.False(new SegmentScheduler(10_000_000, false, 16).SegmentationEnabled);
        Assert.False(new SegmentScheduler(2_097_152, true, 16).SegmentationEnabled);
        Assert.False(new SegmentScheduler(10_000_000, true, 1).SegmentationEnabled);
        Assert.True(new SegmentScheduler(4_194_304, true, 8).SegmentationEnabled);
    }

    [Fact]
    public void SingleStream_UsesUnknownLengthSentinel()
    {
        var scheduler = new SegmentScheduler(-1, false, 16);
        var segment = Assert.Single(scheduler.Snapshot());
        Assert.Equal(0, segment.StartOffset);
        Assert.Equal(-1, segment.EndOffset);
    }

    [Fact]
    public void WorkStealing_SplitsLargestRemainingRange_WithZeroGapsAndOverlaps()
    {
        var total = 32L * 1024 * 1024;
        var scheduler = new SegmentScheduler(total, true, 4, minSplitRemainingBytes: 1024);
        Assert.True(scheduler.HasContiguousCoverage());

        // Simulate worker A being slow: it confirmed only 1 KiB of its 32 MiB range.
        scheduler.UpdateProgress(0, 1024);
        Assert.True(scheduler.TryClaimOrStealSegment(4, out var claim));
        Assert.NotNull(claim);
        Assert.True(claim!.StartOffset > 1024, "the slow donor's trailing range must be split at its midpoint");

        // Repeated splits must partition [0 .. total-1] exactly.
        for (var i = 0; i < 6; i++)
        {
            for (var s = 0; s < 4; s++)
            {
                var snapshot = scheduler.GetSegment(s);
                if (snapshot is not null && snapshot.EndOffset >= 0)
                    scheduler.UpdateProgress(s, snapshot.ConfirmedOffset + 4096);
            }
            if (!scheduler.TryClaimOrStealSegment(4, out _)) break;
            Assert.True(scheduler.HasContiguousCoverage());
        }
        Assert.True(scheduler.HasContiguousCoverage());
    }

    [Fact]
    public void TryClaimOrSteal_RespectsActiveSegmentCeiling()
    {
        var scheduler = new SegmentScheduler(64L * 1024 * 1024, true, 2, 1024);
        Assert.True(scheduler.TryClaimOrStealSegment(2, out _));
        Assert.False(scheduler.TryClaimOrStealSegment(2, out _)); // 2 active segments now
    }

    [Fact]
    public void AllComplete_RequiresEverySegmentPastItsEnd()
    {
        var scheduler = new SegmentScheduler(4096, true, 2, 1024);
        Assert.False(scheduler.AllComplete);
        foreach (var s in scheduler.Snapshot()) scheduler.UpdateProgress(s.SegmentIndex, s.EndOffset + 1);
        Assert.True(scheduler.AllComplete);
    }
}
