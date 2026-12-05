using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.42 (Feature F1 / A1): pins the Engine-restart apply scope detector.
// The bar "Restart engine to apply" must appear if and only if one of the
// 13 Engine-restart-scoped settings differs between the running engine's
// baseline snapshot and the candidate/saved settings.
public sealed class TorrentEngineRestartDetectorTests
{
    private static TorrentSettings Baseline() => new();

    [Fact]
    public void IdenticalSnapshots_NoRestartRequired()
    {
        var a = Baseline();
        var b = Baseline();

        var detect = TorrentEngineRestartDetector.Detect(a, b);

        Assert.False(detect.RequiresEngineRestart);
        Assert.Empty(detect.ChangedRestartKeys);
    }

    [Fact]
    public void EveryEngineRestartSetting_TriggersExactKey()
    {
        var baseline = Baseline();
        var candidate = Baseline();

        // Flip EVERY engine-restart-scoped setting; each must be reported by name.
        var expectations = new Dictionary<string, Action<TorrentSettings>>
        {
            [nameof(TorrentSettings.PortMode)] = s => s.PortMode = TorrentPortMode.Fixed,
            [nameof(TorrentSettings.ListenPortMin)] = s => s.ListenPortMin = 7000,
            [nameof(TorrentSettings.ListenPortMax)] = s => s.ListenPortMax = 7099,
            [nameof(TorrentSettings.FixedTcpPort)] = s => s.FixedTcpPort = 6889,
            [nameof(TorrentSettings.FixedUdpPort)] = s => s.FixedUdpPort = 6890,
            [nameof(TorrentSettings.EnableDht)] = s => s.EnableDht = !s.EnableDht,
            [nameof(TorrentSettings.EnableDht6)] = s => s.EnableDht6 = !s.EnableDht6,
            [nameof(TorrentSettings.BindInterface)] = s => s.BindInterface = "10.10.10.10",
            [nameof(TorrentSettings.SeedDetachFromQueue)] = s => s.SeedDetachFromQueue = !s.SeedDetachFromQueue,
            [nameof(TorrentSettings.ControlFileSaveIntervalSeconds)] = s => s.ControlFileSaveIntervalSeconds = 120,
            [nameof(TorrentSettings.DiskCacheMegabytes)] = s => s.DiskCacheMegabytes = 64,
            [nameof(TorrentSettings.DhtRoutingTableFile)] = s => s.DhtRoutingTableFile = "d:\\tbl\\dht.dat",
            [nameof(TorrentSettings.DisableIpv6)] = s => s.DisableIpv6 = !s.DisableIpv6,
        };

        foreach (var (key, mutate) in expectations)
        {
            var candidateSlice = Baseline();
            mutate(candidateSlice);
            var detect = TorrentEngineRestartDetector.Detect(baseline, candidateSlice);
            Assert.True(detect.RequiresEngineRestart, $"expected engine restart for {key}");
            Assert.Contains(key, detect.ChangedRestartKeys);
            Assert.Single(detect.ChangedRestartKeys);
        }
    }

    [Fact]
    public void ChangedEngineRestartSettings_ReportAllKeys()
    {
        var baseline = Baseline();
        var candidate = Baseline();
        candidate.DiskCacheMegabytes = 32;
        candidate.EnableDht = false;

        var detect = TorrentEngineRestartDetector.Detect(baseline, candidate);

        Assert.True(detect.RequiresEngineRestart);
        Assert.Equal(2, detect.ChangedRestartKeys.Count);
        Assert.Contains(nameof(TorrentSettings.DiskCacheMegabytes), detect.ChangedRestartKeys);
        Assert.Contains(nameof(TorrentSettings.EnableDht), detect.ChangedRestartKeys);
    }

    [Fact]
    public void LiveAndNewTorrentsSettings_NeverTriggerRestart()
    {
        var baseline = Baseline();
        var candidate = Baseline();
        candidate.OverallDownloadLimitBytes = 4096;                       // Live
        candidate.OverallUploadLimitBytes = 4096;                         // Live
        candidate.SeedRatio = 3.0;                                        // NewTorrents
        candidate.FallbackTrackers = "https://a.example/announce";        // NewTorrents
        candidate.MaxPeersPerTorrent = 137;                              // NewTorrents
        candidate.StallTimeoutSeconds = 900;                              // NewTorrents
        candidate.PerTorrentUploadLimitBytes = 123456;                    // NewTorrents

        var detect = TorrentEngineRestartDetector.Detect(baseline, candidate);

        Assert.False(detect.RequiresEngineRestart);
        Assert.Empty(detect.ChangedRestartKeys);
    }

    [Fact]
    public void PersistedOnlyStorageKnobs_AreNotEngineRestartKeys()
    {
        // The three persisted-but-unconsumed storage knobs are Gannet-scoped in
        // this build; changing them must never demand an engine restart.
        var baseline = Baseline();
        var candidate = Baseline();
        candidate.TorrentFileFolder = "D:\\torrents";
        candidate.MetadataCacheFolder = "D:\\meta";
        candidate.MetadataUnusedDays = 30;

        var detect = TorrentEngineRestartDetector.Detect(baseline, candidate);

        Assert.False(detect.RequiresEngineRestart);
        Assert.Empty(detect.ChangedRestartKeys);
    }

    [Fact]
    public void NullSnapshots_NoRestart()
    {
        Assert.False(TorrentEngineRestartDetector.Detect(null, Baseline()).RequiresEngineRestart);
        Assert.False(TorrentEngineRestartDetector.Detect(Baseline(), null).RequiresEngineRestart);
        Assert.False(TorrentEngineRestartDetector.Detect(null, null).RequiresEngineRestart);
    }
}
