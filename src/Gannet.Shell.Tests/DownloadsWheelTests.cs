using Xunit;

namespace Gannet.Shell.Tests;

public class DownloadsWheelTests
{
    [Fact]
    public void OneNotchDown_Scrolls54Pixels()
    {
        Assert.Equal(54.0, MainWindow.DownloadsWheelPixels(-120), 6);
    }

    [Fact]
    public void SmallHighResDelta_ScrollsProportionally()
    {
        Assert.Equal(13.5, MainWindow.DownloadsWheelPixels(-30), 6);
    }

    [Fact]
    public void OneNotchUp_ScrollsNegative54Pixels()
    {
        Assert.Equal(-54.0, MainWindow.DownloadsWheelPixels(120), 6);
    }

    [Fact]
    public void ZeroDelta_ScrollsZeroPixels()
    {
        Assert.Equal(0.0, MainWindow.DownloadsWheelPixels(0), 6);
    }

    [Theory]
    [InlineData(-120, 54.0)]
    [InlineData(-30, 13.5)]
    [InlineData(120, -54.0)]
    [InlineData(0, 0.0)]
    public void ScrollWheelBehavior_WheelPixels_MatchesExpected(int delta, double expected)
    {
        Assert.Equal(expected, ScrollWheelBehavior.WheelPixels(delta), 6);
    }

    [Theory]
    [InlineData(-120)]
    [InlineData(-30)]
    [InlineData(120)]
    [InlineData(0)]
    public void MainWindow_DownloadsWheelPixels_MatchesScrollWheelBehavior(int delta)
    {
        Assert.Equal(ScrollWheelBehavior.WheelPixels(delta), MainWindow.DownloadsWheelPixels(delta), 6);
    }
}
