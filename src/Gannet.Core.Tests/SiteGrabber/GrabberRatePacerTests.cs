using Gannet.Core.SiteGrabber;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.SiteGrabber;

public class GrabberRatePacerTests
{
    [Fact]
    public async Task MaxRequestsPerSecond_ClampedToFour_ReservesAtLeast250MsApart()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        var pacer = new GrabberRatePacer(clock, 100);
        Assert.Equal(4, pacer.MaxRequestsPerSecond);

        var first = pacer.Reserve();
        clock.Advance(TimeSpan.FromMilliseconds(50));
        var second = pacer.Reserve();
        clock.Advance(TimeSpan.FromMilliseconds(50));
        var third = pacer.Reserve();

        Assert.True(second - first >= TimeSpan.FromMilliseconds(250), $"{second - first}");
        Assert.True(third - second >= TimeSpan.FromMilliseconds(250), $"{third - second}");
        Assert.Equal(3, pacer.ReservationCount);
        await Task.CompletedTask;
    }

    [Fact]
    public void RobotsCrawlDelay_TwoSeconds_OverridesFourRequestsPerSecond()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        var pacer = new GrabberRatePacer(clock, 4);
        pacer.SetCrawlDelay(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), pacer.EffectiveInterval);

        var first = pacer.Reserve();
        var second = pacer.Reserve();
        Assert.Equal(TimeSpan.FromSeconds(2), second - first);

        pacer.SetCrawlDelay(TimeSpan.FromSeconds(99999));
        Assert.Equal(TimeSpan.FromSeconds(GrabberScopeOptions.MaxRobotsCrawlDelaySeconds), pacer.EffectiveInterval);
    }
}
