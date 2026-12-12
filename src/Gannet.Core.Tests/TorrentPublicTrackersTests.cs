using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public sealed class TorrentPublicTrackersTests
{
    [Fact]
    public void EnsureTrackers_WithNullOrEmpty_ReturnsOriginal()
    {
        Assert.Null(TorrentPublicTrackers.EnsureTrackers(null!));
        Assert.Equal("", TorrentPublicTrackers.EnsureTrackers(""));
        Assert.Equal("   ", TorrentPublicTrackers.EnsureTrackers("   "));
    }

    [Fact]
    public void EnsureTrackers_WhenAlreadyHasTrackers_ReturnsOriginalUnchanged()
    {
        var privateMagnet = "magnet:?xt=urn:btih:a71db55f1d33e2d14b4fc0392ab224b6e8284cb9&dn=PrivateMovie&tr=https%3A%2F%2Ftracker.privatesite.org%2Fannounce%3Fpasskey%3Dsecret123";
        var result = TorrentPublicTrackers.EnsureTrackers(privateMagnet);
        Assert.Equal(privateMagnet, result);
    }

    [Fact]
    public void EnsureTrackers_WhenBareMagnetWithoutTrackers_AppendsPublicTrackers()
    {
        var bareMagnet = "magnet:?xt=urn:btih:a71db55f1d33e2d14b4fc0392ab224b6e8284cb9&dn=Torrentio_1080p";
        var result = TorrentPublicTrackers.EnsureTrackers(bareMagnet);

        Assert.StartsWith(bareMagnet, result);
        Assert.Contains("&tr=", result);
        Assert.Contains("opentrackr.org", result);
        Assert.Contains("openbittorrent.com", result);

        // Verify that the augmented magnet still parses validly with MagnetLink.TryParse
        Assert.True(MagnetLink.TryParse(result, out var info, out var error), error);
        Assert.Equal("a71db55f1d33e2d14b4fc0392ab224b6e8284cb9", info.InfoHash);
        Assert.Equal("Torrentio_1080p", info.DisplayName);
        Assert.True(info.Trackers.Count >= TorrentPublicTrackers.Trackers.Count);
    }

    [Fact]
    public void EnsureTrackers_WhenOptedOut_ReturnsBareMagnetUnchanged()
    {
        var bareMagnet = "magnet:?xt=urn:btih:a71db55f1d33e2d14b4fc0392ab224b6e8284cb9&dn=Torrentio_1080p";
        var result = TorrentPublicTrackers.EnsureTrackers(bareMagnet, addPublicTrackers: false);

        Assert.Equal(bareMagnet, result);
        Assert.DoesNotContain("tr=", result);
        Assert.False(TorrentPublicTrackers.HasTrackers(bareMagnet));
        Assert.True(TorrentPublicTrackers.HasTrackers(result + "&tr=x"));
    }

    [Fact]
    public void DhtBootstrapNodes_ContainsStandardRouters()
    {
        Assert.Contains("router.bittorrent.com:6881", TorrentPublicTrackers.DhtBootstrapNodes);
        Assert.Contains("dht.transmissionbt.com:6881", TorrentPublicTrackers.DhtBootstrapNodes);
    }
}
