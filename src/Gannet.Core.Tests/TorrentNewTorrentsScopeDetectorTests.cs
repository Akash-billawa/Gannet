using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): pins the
// New-torrents apply scope detector. The "Apply to running torrents" bar shows
// iff HasNewTorrentsChanges; editing any of the 25 seeded settings must flip
// it; editing Live or Engine-restart settings must never flip it.
public sealed class TorrentNewTorrentsScopeDetectorTests
{
    private static TorrentSettings Baseline() => new();

    [Fact]
    public void IdenticalSnapshots_NoChanges()
    {
        var a = Baseline();
        var b = Baseline();

        var detect = TorrentNewTorrentsScopeDetector.Detect(a, b);

        Assert.False(detect.HasNewTorrentsChanges);
        Assert.Empty(detect.ChangedNewTorrentsKeys);
    }

    [Fact]
    public void EveryNewTorrentsSetting_TriggersExactKey()
    {
        var expectations = new Dictionary<string, Action<TorrentSettings>>
        {
            [nameof(TorrentSettings.TorrentLinksAsPayload)] = s => s.TorrentLinksAsPayload = !s.TorrentLinksAsPayload,
            [nameof(TorrentSettings.AfterMetadataAction)] = s => s.AfterMetadataAction = TorrentAfterMetadataAction.AllFiles,
            [nameof(TorrentSettings.AutoStartAfterSelection)] = s => s.AutoStartAfterSelection = !s.AutoStartAfterSelection,
            [nameof(TorrentSettings.AutoStartSizeLimitBytes)] = s => s.AutoStartSizeLimitBytes = 2_000_000_000,
            [nameof(TorrentSettings.MetadataHintTimeoutSeconds)] = s => s.MetadataHintTimeoutSeconds = 180,
            [nameof(TorrentSettings.MetadataCancelTimeoutSeconds)] = s => s.MetadataCancelTimeoutSeconds = 45,
            [nameof(TorrentSettings.KeepFetchedMetadata)] = s => s.KeepFetchedMetadata = !s.KeepFetchedMetadata,
            [nameof(TorrentSettings.ReverifyExistingData)] = s => s.ReverifyExistingData = TorrentVerificationMode.Off,
            [nameof(TorrentSettings.FileAllocation)] = s => s.FileAllocation = TorrentFileAllocationMode.Falloc,
            [nameof(TorrentSettings.AutoFileAllocationByVolume)] = s => s.AutoFileAllocationByVolume = !s.AutoFileAllocationByVolume,
            [nameof(TorrentSettings.EnablePeerExchange)] = s => s.EnablePeerExchange = !s.EnablePeerExchange,
            [nameof(TorrentSettings.EnableLocalPeerDiscovery)] = s => s.EnableLocalPeerDiscovery = !s.EnableLocalPeerDiscovery,
            [nameof(TorrentSettings.FallbackTrackers)] = s => s.FallbackTrackers = "https://a.example/announce",
            [nameof(TorrentSettings.ExcludedTrackers)] = s => s.ExcludedTrackers = "https://b.example/announce",
            [nameof(TorrentSettings.TrackerConnectTimeoutSeconds)] = s => s.TrackerConnectTimeoutSeconds = 25,
            [nameof(TorrentSettings.EncryptionMode)] = s => s.EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload,
            [nameof(TorrentSettings.StallTimeoutSeconds)] = s => s.StallTimeoutSeconds = 600,
            [nameof(TorrentSettings.SeedGoal)] = s => s.SeedGoal = TorrentSeedGoalMode.UntilRatio,
            [nameof(TorrentSettings.SeedRatio)] = s => s.SeedRatio = 3.5,
            [nameof(TorrentSettings.SeedTimeMinutes)] = s => s.SeedTimeMinutes = 240,
            [nameof(TorrentSettings.SeedCompletionAction)] = s => s.SeedCompletionAction = TorrentCompletionAction.RemoveAndKeepFiles,
            [nameof(TorrentSettings.FreeSpaceReserveBytes)] = s => s.FreeSpaceReserveBytes = 2L * 1024 * 1024 * 1024,
            [nameof(TorrentSettings.TrackerIntervalSeconds)] = s => s.TrackerIntervalSeconds = 90,
            [nameof(TorrentSettings.TrackerTimeoutSeconds)] = s => s.TrackerTimeoutSeconds = 9,
            [nameof(TorrentSettings.PreviewPriority)] = s => s.PreviewPriority = TorrentPreviewPriority.HeadAndTail,
        };

        var baseline = Baseline();
        foreach (var (key, mutate) in expectations)
        {
            var candidate = Baseline();
            mutate(candidate);
            var detect = TorrentNewTorrentsScopeDetector.Detect(baseline, candidate);
            Assert.True(detect.HasNewTorrentsChanges, $"expected New-torrents change for {key}");
            Assert.Single(detect.ChangedNewTorrentsKeys);
            Assert.Contains(key, detect.ChangedNewTorrentsKeys);
        }
    }

    [Fact]
    public void ChangedMultipleKeys_ReportsAll()
    {
        var baseline = Baseline();
        var candidate = Baseline();
        candidate.TrackerConnectTimeoutSeconds = 25;
        candidate.SeedGoal = TorrentSeedGoalMode.UntilStopped;
        candidate.EnablePeerExchange = false;

        var detect = TorrentNewTorrentsScopeDetector.Detect(baseline, candidate);

        Assert.True(detect.HasNewTorrentsChanges);
        Assert.Equal(3, detect.ChangedNewTorrentsKeys.Count);
        Assert.Contains(nameof(TorrentSettings.TrackerConnectTimeoutSeconds), detect.ChangedNewTorrentsKeys);
        Assert.Contains(nameof(TorrentSettings.SeedGoal), detect.ChangedNewTorrentsKeys);
        Assert.Contains(nameof(TorrentSettings.EnablePeerExchange), detect.ChangedNewTorrentsKeys);
    }

    [Fact]
    public void LiveAndEngineRestartSettings_NeverTriggerChanges()
    {
        var baseline = Baseline();
        var candidate = Baseline();
        // Live scope
        candidate.OverallDownloadLimitBytes = 4096;
        candidate.OverallUploadLimitBytes = 4096;
        candidate.PerTorrentDownloadLimitBytes = 4096;
        candidate.MaxPeersPerTorrent = 137;
        candidate.RequestPeerSpeedLimitKbps = 83;
        // Engine-restart scope
        candidate.PortMode = TorrentPortMode.Fixed;
        candidate.FixedTcpPort = 6889;
        candidate.FixedUdpPort = 6890;
        candidate.ListenPortMin = 7000;
        candidate.EnableDht = !candidate.EnableDht;
        candidate.EnableDht6 = !candidate.EnableDht6;
        candidate.DisableIpv6 = !candidate.DisableIpv6;
        candidate.DiskCacheMegabytes = 64;
        candidate.ControlFileSaveIntervalSeconds = 120;
        candidate.SeedDetachFromQueue = !candidate.SeedDetachFromQueue;
        candidate.BindInterface = "10.10.10.10";
        candidate.DhtRoutingTableFile = "D:\\tbl\\dht.dat";

        var detect = TorrentNewTorrentsScopeDetector.Detect(baseline, candidate);

        Assert.False(detect.HasNewTorrentsChanges);
        Assert.Empty(detect.ChangedNewTorrentsKeys);
    }

    [Fact]
    public void NullSnapshots_NoChanges()
    {
        Assert.False(TorrentNewTorrentsScopeDetector.Detect(null, Baseline()).HasNewTorrentsChanges);
        Assert.False(TorrentNewTorrentsScopeDetector.Detect(Baseline(), null).HasNewTorrentsChanges);
        Assert.False(TorrentNewTorrentsScopeDetector.Detect(null, null).HasNewTorrentsChanges);
    }
}
