using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Shell.Tests;

public class DownloadProgressChipTests
{
    [Fact]
    public void SegmentChipLabel_RunningWithZeroBytes_ReturnsConnecting()
    {
        var snapshot = new ConnectionSnapshot
        {
            Connection = 1,
            Segment = 0,
            Start = 0,
            End = 1023,
            Downloaded = 0,
            Status = SegmentStatus.Running
        };

        Assert.Equal("connecting", DownloadProgressDialog.SegmentChipLabel(snapshot));
    }

    [Fact]
    public void SegmentChipLabel_RunningWithBytes_ReturnsDownloading()
    {
        var snapshot = new ConnectionSnapshot
        {
            Connection = 1,
            Segment = 0,
            Start = 0,
            End = 1023,
            Downloaded = 10,
            Status = SegmentStatus.Running
        };

        Assert.Equal("downloading", DownloadProgressDialog.SegmentChipLabel(snapshot));
    }

    [Fact]
    public void SegmentChipLabel_Pending_ReturnsPending()
    {
        var snapshot = new ConnectionSnapshot
        {
            Connection = 2,
            Segment = 1,
            Start = 1024,
            End = 2047,
            Downloaded = 0,
            Status = SegmentStatus.Pending
        };

        Assert.Equal("pending", DownloadProgressDialog.SegmentChipLabel(snapshot));
    }

    [Fact]
    public void SegmentChipLabel_Completed_ReturnsDone()
    {
        var snapshot = new ConnectionSnapshot
        {
            Connection = 1,
            Segment = 0,
            Start = 0,
            End = 1023,
            Downloaded = 1024,
            Status = SegmentStatus.Completed
        };

        Assert.Equal("done", DownloadProgressDialog.SegmentChipLabel(snapshot));
    }
}
