using Xunit;

namespace Gannet.Shell.Tests;

public sealed class WindowCoordinatorTests
{
    private static CaptureItem MakeCapture(string url, string referrer = "", string stagedPath = "") =>
        new(url, referrer, "file.bin", "file", StagedFilePath: stagedPath);

    [Fact]
    public void DecideCapture_NoOpenUrl_ReturnsOpenNew()
    {
        var coordinator = new WindowCoordinator();

        var decision = coordinator.DecideCapture("https://example.com/a.zip");

        Assert.Equal(CaptureDecision.OpenNew, decision);
    }

    [Fact]
    public void DecideCapture_SameUrlDifferentCase_ReturnsActivateExisting()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/File.zip"));

        var decision = coordinator.DecideCapture("HTTPS://EXAMPLE.COM/file.zip");

        Assert.Equal(CaptureDecision.ActivateExisting, decision);
    }

    [Fact]
    public void DecideCapture_DifferentUrlWhileOpen_ReturnsQueue()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/a.zip"));

        var decision = coordinator.DecideCapture("https://example.com/b.zip");

        Assert.Equal(CaptureDecision.Queue, decision);
    }

    [Fact]
    public void TryBeginCapture_WhenAlreadyOpen_ReturnsFalse()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/a.zip"));

        Assert.False(coordinator.TryBeginCapture("https://example.com/b.zip"));
        Assert.Equal(CaptureDecision.ActivateExisting, coordinator.DecideCapture("https://example.com/a.zip"));
    }

    [Fact]
    public void CompleteCapture_Accepted_DrainsQueuedItemsSequentiallyWithPayload()
    {
        var coordinator = new WindowCoordinator();
        var item1 = MakeCapture("https://example.com/1.zip");
        var item2 = MakeCapture("https://example.com/2.zip", referrer: "https://example.com/page", stagedPath: @"C:\temp\2.bin");
        var item3 = MakeCapture("https://example.com/3.zip");

        Assert.True(coordinator.TryBeginCapture(item1.Url));
        coordinator.EnqueueCapture(item2);
        coordinator.EnqueueCapture(item3);
        Assert.Equal(2, coordinator.PendingCaptureCount);

        Assert.True(coordinator.TryCompleteCapture(accepted: true, out var next2));
        Assert.Equal(item2, next2);
        Assert.Equal(1, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.ActivateExisting, coordinator.DecideCapture(item2.Url));

        var nextUrl3 = coordinator.CompleteCapture(accepted: true);
        Assert.Equal(item3.Url, nextUrl3);
        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.ActivateExisting, coordinator.DecideCapture(item3.Url));

        Assert.Null(coordinator.CompleteCapture(accepted: true));
        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture(item1.Url));
    }

    [Fact]
    public void CompleteCapture_Cancelled_DrainsNextQueued()
    {
        var coordinator = new WindowCoordinator();
        var item2 = MakeCapture("https://example.com/2.zip");
        var item3 = MakeCapture("https://example.com/3.zip");

        Assert.True(coordinator.TryBeginCapture("https://example.com/1.zip"));
        coordinator.EnqueueCapture(item2);
        coordinator.EnqueueCapture(item3);
        Assert.Equal(2, coordinator.PendingCaptureCount);

        Assert.True(coordinator.TryCompleteCapture(accepted: false, out var next2));
        Assert.Equal(item2, next2);
        Assert.Equal(1, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.ActivateExisting, coordinator.DecideCapture(item2.Url));

        var nextUrl3 = coordinator.CompleteCapture(accepted: false);
        Assert.Equal(item3.Url, nextUrl3);
        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.ActivateExisting, coordinator.DecideCapture(item3.Url));

        Assert.Null(coordinator.CompleteCapture(accepted: false));
        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture(item2.Url));
    }

    [Fact]
    public void EnqueueCapture_DuplicateOpenOrPendingUrl_IsIgnored()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/open.zip"));

        coordinator.EnqueueCapture(MakeCapture("HTTPS://EXAMPLE.COM/OPEN.ZIP"));
        Assert.Equal(0, coordinator.PendingCaptureCount);

        coordinator.EnqueueCapture(MakeCapture("https://example.com/next.zip"));
        Assert.Equal(1, coordinator.PendingCaptureCount);

        coordinator.EnqueueCapture(MakeCapture("HTTPS://EXAMPLE.COM/NEXT.ZIP"));
        Assert.Equal(1, coordinator.PendingCaptureCount);
    }

    [Fact]
    public void ClearCaptures_ResetsOpenAndQueuedState()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/1.zip"));
        coordinator.EnqueueCapture(MakeCapture("https://example.com/2.zip"));

        coordinator.ClearCaptures();

        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(0, coordinator.CurrentCapturePosition);
        Assert.Equal(0, coordinator.TotalCaptures);
        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture("https://example.com/1.zip"));
    }

    [Fact]
    public void CancelAllCaptures_ClearsQueueAndResetsCounters()
    {
        var coordinator = new WindowCoordinator();
        Assert.True(coordinator.TryBeginCapture("https://example.com/1.zip"));
        coordinator.EnqueueCapture(MakeCapture("https://example.com/2.zip"));
        coordinator.EnqueueCapture(MakeCapture("https://example.com/3.zip"));
        Assert.Equal("https://example.com/2.zip", coordinator.CompleteCapture(accepted: true));
        Assert.Equal(2, coordinator.CurrentCapturePosition);
        Assert.Equal(3, coordinator.TotalCaptures);

        coordinator.CancelAllCaptures();

        Assert.Equal(0, coordinator.PendingCaptureCount);
        Assert.Equal(0, coordinator.CurrentCapturePosition);
        Assert.Equal(0, coordinator.TotalCaptures);
        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture("https://example.com/1.zip"));
    }

    [Fact]
    public void FailCurrentCapture_KeepsItemAtFrontOfQueue()
    {
        var coordinator = new WindowCoordinator();
        var itemA = MakeCapture("https://example.com/a.zip");
        var itemB = MakeCapture("https://example.com/b.zip");
        Assert.True(coordinator.TryBeginCapture(itemA.Url));
        coordinator.EnqueueCapture(itemB);

        coordinator.FailCurrentCapture(itemA);

        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture(itemA.Url));
        Assert.Equal(2, coordinator.PendingCaptureCount);
        Assert.True(coordinator.TryBeginCapture(itemB.Url));
        Assert.Equal(itemA.Url, coordinator.CompleteCapture(accepted: true));
    }

    [Fact]
    public void PositionAndTotal_TrackIntake()
    {
        var coordinator = new WindowCoordinator();
        Assert.Equal(0, coordinator.CurrentCapturePosition);
        Assert.Equal(0, coordinator.TotalCaptures);

        Assert.True(coordinator.TryBeginCapture("https://example.com/a.zip"));
        Assert.Equal(1, coordinator.CurrentCapturePosition);
        Assert.Equal(1, coordinator.TotalCaptures);

        coordinator.EnqueueCapture(MakeCapture("https://example.com/b.zip"));
        coordinator.EnqueueCapture(MakeCapture("https://example.com/c.zip"));
        Assert.Equal(1, coordinator.CurrentCapturePosition);
        Assert.Equal(3, coordinator.TotalCaptures);

        Assert.Equal("https://example.com/b.zip", coordinator.CompleteCapture(accepted: true));
        Assert.Equal(2, coordinator.CurrentCapturePosition);
        Assert.Equal(3, coordinator.TotalCaptures);

        Assert.Equal("https://example.com/c.zip", coordinator.CompleteCapture(accepted: false));
        Assert.Equal(3, coordinator.CurrentCapturePosition);
        Assert.Equal(3, coordinator.TotalCaptures);

        Assert.Null(coordinator.CompleteCapture(accepted: true));
        Assert.Equal(0, coordinator.CurrentCapturePosition);
        Assert.Equal(0, coordinator.TotalCaptures);
        Assert.Equal(CaptureDecision.OpenNew, coordinator.DecideCapture("https://example.com/a.zip"));
    }
}
