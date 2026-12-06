using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public sealed class TorrentTrackersTests
{
    [Theory]
    [InlineData("https://tracker.example.com/announce", true)]
    [InlineData("http://tracker.example.com:80/announce", true)]
    [InlineData("udp://tracker.example.com:1337/announce", true)]
    [InlineData("UDP://TRACKER.EXAMPLE.COM/abc", true)]
    [InlineData("ftp://tracker.example.com/announce", false)]
    [InlineData("scheme://tracker.example.com/x", false)]
    [InlineData("https://tracker.example.com/anno,unce", false)]
    [InlineData("https://tracker.example.com/has space", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("ht tps://tracker.example.com", false)]
    public void IsValidAnnounce_EnforcesHttpHttpsUdpAndNoControlChars(string line, bool expected)
        => Assert.Equal(expected, TorrentTrackers.IsValidAnnounce(line));

    [Fact]
    public void Merge_KeepsExistingFirstAndDeduplicatesCaseInsensitively()
    {
        var merged = TorrentTrackers.Merge(
            new[] { "udp://tracker.example.com:1337/announce", "https://A.EXAMPLE.COM/announce" },
            new[] { "udp://tracker.example.com:1337/announce", "https://b.example.org/announce" });

        Assert.Equal(new[]
        {
            "udp://tracker.example.com:1337/announce",
            "https://A.EXAMPLE.COM/announce",
            "https://b.example.org/announce"
        }, merged);
    }

    [Fact]
    public void Merge_SkipsInvalidEntries()
    {
        var merged = TorrentTrackers.Merge(
            new[] { "https://valid.example.com/announce", "ftp://invalid.example.com/x", "not a url" },
            new List<string> { "", "https://also-valid.example.com/announce" });

        Assert.Equal(new[] { "https://valid.example.com/announce", "https://also-valid.example.com/announce" }, merged);
    }

    [Fact]
    public void Merge_NullSources_YieldEmpty()
        => Assert.Equal(Array.Empty<string>(), TorrentTrackers.Merge(null, null));
}
