using System.Collections.Generic;
using System.Windows;
using Gannet.Shell;
using Xunit;

namespace Gannet.Shell.Tests;

// The marquee decision is pure: a row is selected when its container bounds
// intersect the drag rectangle, a previously hit row stays selected after it
// scrolls out of view, and a realized row the rectangle leaves is deselected.
public class MarqueeSelectionTests
{
    private static readonly Rect RowOne = new(0, 0, 400, 24);
    private static readonly Rect RowTwo = new(0, 24, 400, 24);
    private static readonly Rect RowThree = new(0, 48, 400, 24);

    [Fact]
    public void RowsIntersectingTheRectangle_AreSelected()
    {
        var one = new DownloadRow();
        var two = new DownloadRow();
        var three = new DownloadRow();
        var accumulated = new HashSet<DownloadRow>();

        var selection = MarqueeSelection.Resolve(
            new[] { (one, RowOne), (two, RowTwo), (three, RowThree) },
            new Rect(0, 25, 400, 30), // crosses rows two and three
            System.Array.Empty<DownloadRow>(),
            accumulated);

        Assert.DoesNotContain(one, selection);
        Assert.Contains(two, selection);
        Assert.Contains(three, selection);
    }

    [Fact]
    public void RowsHitBeforeScrollingOut_StaySelected()
    {
        var one = new DownloadRow();
        var two = new DownloadRow();
        var accumulated = new HashSet<DownloadRow>();

        // First the rectangle crosses row one; then the list scrolls and only
        // row two is realized. Row one is off screen, not deselected.
        MarqueeSelection.Resolve(
            new[] { (one, RowOne) }, new Rect(0, 0, 400, 30),
            System.Array.Empty<DownloadRow>(), accumulated);
        var selection = MarqueeSelection.Resolve(
            new[] { (two, RowOne) }, new Rect(0, 0, 400, 30),
            System.Array.Empty<DownloadRow>(), accumulated);

        Assert.Contains(one, selection);
        Assert.Contains(two, selection);
    }

    [Fact]
    public void DraggingBackOffARealizedRow_DeselectsIt()
    {
        var one = new DownloadRow();
        var two = new DownloadRow();
        var accumulated = new HashSet<DownloadRow>();

        MarqueeSelection.Resolve(
            new[] { (one, RowOne), (two, RowTwo) }, new Rect(0, 0, 400, 60),
            System.Array.Empty<DownloadRow>(), accumulated);
        var selection = MarqueeSelection.Resolve(
            new[] { (one, RowOne), (two, RowTwo) }, new Rect(0, 0, 400, 20),
            System.Array.Empty<DownloadRow>(), accumulated);

        Assert.Contains(one, selection);
        Assert.DoesNotContain(two, selection);
    }

    [Fact]
    public void PreGestureSelection_IsKeptWhenCtrlIsHeld()
    {
        var kept = new DownloadRow();
        var hit = new DownloadRow();
        var accumulated = new HashSet<DownloadRow>();

        var selection = MarqueeSelection.Resolve(
            new[] { (hit, RowOne) }, new Rect(0, 0, 400, 30),
            new[] { kept }, accumulated);

        Assert.Contains(kept, selection);
        Assert.Contains(hit, selection);
    }

    [Theory]
    [InlineData(10, 600, -1)]
    [InlineData(300, 600, 0)]
    [InlineData(595, 600, 1)]
    [InlineData(10, 40, 0)]   // too short for two bands
    [InlineData(35, 40, 0)]
    public void AutoScrollDirection_UsesOnlyTheEdgeBands(double y, double height, int expected)
        => Assert.Equal(expected, MarqueeSelection.AutoScrollDirection(y, height));
}
