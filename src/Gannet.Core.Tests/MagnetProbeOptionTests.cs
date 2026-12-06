using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// S-005 probes: the magnet metadata probe must carry only the magnet's own
// trackers and follow the operator's global discovery switches (spec rule 2).
// It must never inject Gannet fallback/excluded trackers and must never leak
// credentials.
public sealed class MagnetProbeOptionTests
{
    [Fact]
    public void ProbeOptions_WithNoSettings_EmitAria2DefaultsOnly()
    {
        var map = MagnetMetadataProbe.BuildEngineProbeOptions("C:\\probe\\cache");

        Assert.Equal("true", map["bt-metadata-only"]);
        Assert.Equal("true", map["bt-save-metadata"]);
        Assert.Equal("0", map["seed-time"]);
        Assert.Equal("C:/probe/cache", map["dir"]);
        // No tracker keys of any kind, and no discovery keys: aria2 defaults apply.
        Assert.DoesNotContain("bt-tracker", map.Keys);
        Assert.DoesNotContain("bt-exclude-tracker", map.Keys);
        Assert.DoesNotContain("enable-dht", map.Keys);
        Assert.DoesNotContain("enable-dht6", map.Keys);
        Assert.DoesNotContain("enable-peer-exchange", map.Keys);
        Assert.DoesNotContain("bt-enable-lpd", map.Keys);
    }

    [Fact]
    public void ProbeOptions_FollowGlobalDiscoverySwitches()
    {
        var enabled = MagnetMetadataProbe.BuildEngineProbeOptions("C:\\probe\\cache",
            new TorrentSettings
            {
                EnableDht = true,
                EnableDht6 = true,
                EnablePeerExchange = true,
                EnableLocalPeerDiscovery = true
            });

        Assert.Equal("true", enabled["enable-dht"]);
        Assert.Equal("true", enabled["enable-dht6"]);
        Assert.Equal("true", enabled["enable-peer-exchange"]);
        Assert.Equal("true", enabled["bt-enable-lpd"]);

        var disabled = MagnetMetadataProbe.BuildEngineProbeOptions("C:\\probe\\cache",
            new TorrentSettings
            {
                EnableDht = false,
                EnableDht6 = false,
                EnablePeerExchange = false,
                EnableLocalPeerDiscovery = false
            });

        Assert.Equal("false", disabled["enable-dht"]);
        Assert.Equal("false", disabled["enable-dht6"]);
        Assert.Equal("false", disabled["enable-peer-exchange"]);
        Assert.Equal("false", disabled["bt-enable-lpd"]);
    }

    [Fact]
    public void ProbeOptions_NeverCarryTrackersOrCredentials()
    {
        var map = MagnetMetadataProbe.BuildEngineProbeOptions("C:\\probe\\cache",
            new TorrentSettings
            {
                FallbackTrackers = "udp://fallback1.example/announce,udp://fallback2.example/announce",
                ExcludedTrackers = "udp://excluded.example/announce",
                // Deliberately populated settings: the probe must ignore them for trackers.
                EnableDht = true,
                EnablePeerExchange = true
            });

        Assert.DoesNotContain("bt-tracker", map.Keys);
        Assert.DoesNotContain("bt-exclude-tracker", map.Keys);
        var joined = string.Join("\n", map.Select(kvp => $"{kvp.Key}={kvp.Value}"));
        Assert.DoesNotContain("fallback1.example", joined);
        Assert.DoesNotContain("fallback2.example", joined);
        Assert.DoesNotContain("excluded.example", joined);
    }

    [Fact]
    public void ProbeOptions_ArePayloadFree()
    {
        // The probe must be a bt-metadata-only job: no file selection, no seed goal.
        var map = MagnetMetadataProbe.BuildEngineProbeOptions("C:\\probe\\cache", new TorrentSettings());
        Assert.Equal("true", map["bt-metadata-only"]);
        Assert.Equal("true", map["bt-save-metadata"]);
        Assert.DoesNotContain("select-file", map.Keys);
        Assert.DoesNotContain("seed-ratio", map.Keys);
        Assert.DoesNotContain("max-file-not-found", map.Keys);
    }
}
