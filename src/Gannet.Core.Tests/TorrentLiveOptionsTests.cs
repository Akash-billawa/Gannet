using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.38 (AT-11 / D-044): pins the Live apply-scope surfaces that are
// pushed into a RUNNING aria2 engine (aria2.changeGlobalOption) and into
// per-GID jobs (aria2.changeOption). The addTorrent golden map stays
// untouched; these tests pin the new surfaces independently so neither can
// regress silently.
public sealed class TorrentLiveOptionsTests
{
    [Fact]
    public void GlobalMap_EmitsBothOverallLimits_AsPlainBytes_AndZeroMeansUnlimited()
    {
        var settings = new TorrentSettings
        {
            OverallDownloadLimitBytes = 4096,
            OverallUploadLimitBytes = 0,
        };

        var map = TorrentLiveOptions.BuildGlobalOptionMap(settings);

        Assert.Equal("4096", map["max-overall-download-limit"]);
        Assert.Equal("0", map["max-overall-upload-limit"]);
    }

    [Fact]
    public void GlobalMap_OmitsMaxConcurrentDownloads_WhenSettingIsInheritSentinel()
    {
        var inherited = new TorrentSettings { ConcurrentTorrents = 0 };

        var map = TorrentLiveOptions.BuildGlobalOptionMap(inherited);

        Assert.DoesNotContain("max-concurrent-downloads", map.Keys);

        var explicitQueue = new TorrentSettings { ConcurrentTorrents = 3 };
        var map2 = TorrentLiveOptions.BuildGlobalOptionMap(explicitQueue);
        Assert.Equal("3", map2["max-concurrent-downloads"]);
    }

    [Fact]
    public void GlobalMap_NeverEmitsPerGidKeys_AndNeverEmitsMaxOpenFiles()
    {
        // max-open-files is not a global option name in aria2 1.37 (only
        // bt-max-open-files exists, scoped per torrent job) - the persistent
        // MaxOpenFiles knob is per-job via the addTorrent map and is
        // intentionally absent from the global surface.
        var settings = new TorrentSettings { MaxOpenFiles = 321, ConcurrentTorrents = 2 };

        var map = TorrentLiveOptions.BuildGlobalOptionMap(settings);

        Assert.DoesNotContain("max-download-limit", map.Keys);
        Assert.DoesNotContain("max-upload-limit", map.Keys);
        Assert.DoesNotContain("bt-max-peers", map.Keys);
        Assert.DoesNotContain("max-open-files", map.Keys);
        Assert.DoesNotContain("bt-max-open-files", map.Keys);
    }

    [Fact]
    public void PerGidMap_MirrorsTheAddTorrentGoldenMap_ForLiveKnobsOnly()
    {
        var settings = new TorrentSettings
        {
            PerTorrentDownloadLimitBytes = 512 * 1024,
            PerTorrentUploadLimitBytes = 256 * 1024,
            MaxPeersPerTorrent = 137,
            RequestPeerSpeedLimitKbps = 75,
            // Everything below must NOT leak into the per-gid live surface:
            SeedRatio = 5.0,
            SeedTimeMinutes = 9.0,
            FallbackTrackers = "https://fallback.example/announce",
        };

        var live = TorrentLiveOptions.BuildPerGidOptionMap(settings);

        Assert.Equal("524288", live["max-download-limit"]);
        Assert.Equal("262144", live["max-upload-limit"]);
        Assert.Equal("137", live["bt-max-peers"]);
        Assert.Equal("75K", live["bt-request-peer-speed-limit"]);

        // Seeding and tracker knobs are next-torrent / add-time scope by
        // design: pushing them onto a running row would stop seeds or leak
        // tracker injection policy changes into live connections.
        Assert.DoesNotContain("seed-ratio", live.Keys);
        Assert.DoesNotContain("seed-time", live.Keys);
        Assert.DoesNotContain("bt-stop-timeout", live.Keys);
        Assert.DoesNotContain("bt-tracker", live.Keys);
        Assert.DoesNotContain("enable-dht", live.Keys);
        Assert.DoesNotContain("enable-peer-exchange", live.Keys);
        Assert.DoesNotContain("listen-port", live.Keys);
    }

    [Fact]
    public void PerGidMap_DefaultsStayExplicitAndCompatibleWithUnset()
    {
        // Zero limits mean "unlimited" (aria2 treats 0 as unset); the default
        // settings must therefore serialize to the same values the golden
        // addTorrent map produces for these knobs.
        var defaults = new TorrentSettings();
        var addTime = TorrentOptionBuilder.Build(defaults).Options;
        var live = TorrentLiveOptions.BuildPerGidOptionMap(defaults);

        Assert.Equal(addTime["max-download-limit"], live["max-download-limit"]);
        Assert.Equal(addTime["max-upload-limit"], live["max-upload-limit"]);
        Assert.Equal(addTime["bt-max-peers"], live["bt-max-peers"]);
        Assert.Equal(addTime["bt-request-peer-speed-limit"], live["bt-request-peer-speed-limit"]);
    }

    [Fact]
    public void Builders_ThrowOnNullSettings()
    {
        Assert.Throws<ArgumentNullException>(() => TorrentLiveOptions.BuildGlobalOptionMap(null!));
        Assert.Throws<ArgumentNullException>(() => TorrentLiveOptions.BuildPerGidOptionMap(null!));
    }
}
