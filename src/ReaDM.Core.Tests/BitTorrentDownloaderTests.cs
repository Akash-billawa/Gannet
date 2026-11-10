using ReaDM.Core.Engine;

namespace ReaDM.Core.Tests;

public sealed class BitTorrentDownloaderTests
{
    [Fact]
    public void ProgressLine_ParsesBinaryCount()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#104e4a 173MiB/712MiB(24%) CN:28 SD:7 DL:36MiB ETA:14s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal((long)(173 * 1024 * 1024), downloaded);
        Assert.Equal((long)(712L * 1024 * 1024), total);
        Assert.Equal(24.0, percent, 3);
    }

    [Fact]
    public void ProgressLine_ParsesDecimalAndGiB()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#cff1e1 1.5GiB/3.0GiB(50%) CN:5 DL:10MiB ETA:90s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal((long)(1.5 * 1024 * 1024 * 1024), downloaded);
        Assert.Equal((long)(3.0 * 1024 * 1024 * 1024), total);
        Assert.Equal(50.0, percent, 3);
    }

    [Fact]
    public void ProgressLine_RejectsNoise()
    {
        Assert.False(BitTorrentDownloader.TryParseProgressLine(
            " *** Download Progress Summary as of Tue Nov 10 18:07:59 2026 *** ",
            out _, out _, out _));
        Assert.False(BitTorrentDownloader.TryParseProgressLine(
            "FILE: C:/Users/Akash/Downloads/kali-linux-2026.3-iso",
            out _, out _, out _));
        Assert.False(BitTorrentDownloader.TryParseProgressLine("", out _, out _, out _));
    }

    [Fact]
    public void ProgressLine_ParsesExactBytes()
    {
        var ok = BitTorrentDownloader.TryParseProgressLine(
            "[#a1b2c3 67108864B/134217728B(50%) CN:0 DL:1MiB ETA:60s]",
            out var downloaded, out var total, out var percent);

        Assert.True(ok);
        Assert.Equal(67_108_864L, downloaded);
        Assert.Equal(134_217_728L, total);
        Assert.Equal(50.0, percent, 3);
    }
}
