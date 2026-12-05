using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public class SegmentationTests
{
    [Fact]
    public void Plan_CoversEverythingContiguous()
    {
        var total = 10L << 20;
        var segments = Segmentation.PlanSegments(total, 8);

        Assert.True(segments.Count >= 2 && segments.Count <= 8);
        Assert.Equal(0, segments[0].Start);
        var expectedEnd = -1L;
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            Assert.Equal(expectedEnd + 1, s.Start);
            Assert.Equal(i, s.Index);
            expectedEnd = s.End;
        }
        Assert.Equal(total - 1, expectedEnd);
        Assert.All(segments, s => Assert.True(s.Remaining > 0));
    }

    [Fact]
    public void Plan_SmallFile_UsesOneSegment()
    {
        var segments = Segmentation.PlanSegments(100, 8);
        var single = Assert.Single(segments);
        Assert.Equal(99, single.End);
    }

    [Fact]
    public void Plan_ZeroTotal_IsOneEmptySegment()
    {
        var segments = Segmentation.PlanSegments(0, 8);
        var single = Assert.Single(segments);
        Assert.True(single.IsComplete || single.Remaining == 0);
    }

    [Fact]
    public void Plan_LargeFile_NeverExceeds32Connections()
    {
        var total = 100L << 20;
        var segments = Segmentation.PlanSegments(total, 32);
        Assert.Equal(32, segments.Count);
    }

    [Fact]
    public void Split_BisectsRemainingRegion()
    {
        var segment = new SegmentState { Index = 0, Start = 0, End = (4L << 20) - 1, Status = SegmentStatus.Running, Owner = 1 };
        var ok = Segmentation.TrySplit(segment, 5, Segmentation.MinPieceSize, 2, out var extra);

        Assert.True(ok);
        Assert.NotNull(extra);
        Assert.Equal((2L << 20) + 1, extra.Start);
        Assert.Equal((4L << 20) - 1, extra.End);
        Assert.Equal((2L << 20), segment.End);
        Assert.Equal(0, extra.Downloaded);
        Assert.Equal(2, extra.Owner);
        var leftRemaining = segment.End - segment.Start + 1 - segment.Downloaded;
        Assert.True(leftRemaining >= Segmentation.MinPieceSize);
        Assert.True(extra.Remaining >= Segmentation.MinPieceSize);
    }

    [Fact]
    public void Split_TooSmall_IsNoOp()
    {
        var segment = new SegmentState { Index = 0, Start = 0, End = (2L << 20) - 2, Status = SegmentStatus.Running, Owner = 1 };
        var ok = Segmentation.TrySplit(segment, 9, Segmentation.MinPieceSize, 2, out var extra);

        Assert.False(ok);
        Assert.Null(extra);
        Assert.Equal((2L << 20) - 2, segment.End);
    }

    [Fact]
    public void Split_RequiresRunningStatus()
    {
        var segment = new SegmentState { Index = 0, Start = 0, End = (8L << 20) - 1, Status = SegmentStatus.Pending };
        var ok = Segmentation.TrySplit(segment, 9, Segmentation.MinPieceSize, 2, out _);

        Assert.False(ok);
    }
}
