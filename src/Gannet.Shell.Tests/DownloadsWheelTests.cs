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
}
