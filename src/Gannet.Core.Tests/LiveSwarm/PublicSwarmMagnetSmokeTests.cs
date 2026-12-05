using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests.LiveSwarm;

// Opt-in regression smoke for the public DHT/tracker path. It deliberately uses
// a stable, well-seeded public torrent and real aria2c metadata-only probing;
// no payload is downloaded. CI skips it unless GANNET_LIVE_SWARM=1 is set.
public sealed class PublicSwarmMagnetSmokeTests : IDisposable
{
    private readonly string _dir;

    public PublicSwarmMagnetSmokeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-live-swarm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [LiveSwarmFact]
    [Trait("Category", "LiveSwarm")]
    public async Task SintelMagnet_ResolvesMetadataFromPublicSwarm()
    {
        var aria2c = LiveSwarmTestSupport.FindAria2c();
        Assert.False(string.IsNullOrWhiteSpace(aria2c),
            "GANNET_LIVE_SWARM=1 requires aria2c.exe via GANNET_ARIA2_EXE or publish_out/aria2c.exe.");

        var settings = new TorrentSettings
        {
            DhtRoutingTableFile = Path.Combine(_dir, "dht.dat"),
            EnableDht = true,
            EnableDht6 = false,
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = false
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var result = await MagnetMetadataProbe.ScanAsync(
            aria2c!, LiveSwarmTestSupport.SintelMagnet, cts.Token,
            cancelTimeout: TimeSpan.FromSeconds(90), settings: settings);

        Assert.True(result.Available, result.Error ?? "public-swarm metadata probe returned no preview");
        var preview = result.Preview;
        Assert.NotNull(preview);
        Assert.Equal(LiveSwarmTestSupport.SintelInfoHash, preview!.InfoHashHex);
        Assert.Equal("Sintel", preview.Name);
        Assert.True(preview.MultiFile);
        Assert.True(preview.Files.Count >= 10, $"expected the Sintel file list, got {preview.Files.Count} file(s)");
        Assert.Contains(preview.Files, file =>
            file.Path.EndsWith("Sintel.mp4", StringComparison.OrdinalIgnoreCase)
            && file.Length == 129_241_752);
    }

}
