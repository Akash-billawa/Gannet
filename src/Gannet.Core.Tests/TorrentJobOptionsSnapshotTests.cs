using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): pins the
// TorrentJobOptionsSnapshot contract — the job retains the New-torrents values
// it was submitted with until the user opts into "Apply to running torrents",
// which re-stamps the snapshot from the new globals.
public sealed class TorrentJobOptionsSnapshotTests
{
    private static TorrentSettings Globals() => new()
    {
        TorrentLinksAsPayload = false,
        KeepFetchedMetadata = false,
        ReverifyExistingData = TorrentVerificationMode.Always,
        FileAllocation = TorrentFileAllocationMode.Falloc,
        AutoFileAllocationByVolume = false,
        EnablePeerExchange = false,
        EnableLocalPeerDiscovery = true,
        FallbackTrackers = "https://one.example/announce,https://two.example/announce",
        ExcludedTrackers = "https://bad.example/announce",
        TrackerConnectTimeoutSeconds = 25,
        TrackerTimeoutSeconds = 9,
        TrackerIntervalSeconds = 120,
        EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload,
        StallTimeoutSeconds = 600,
        SeedGoal = TorrentSeedGoalMode.UntilRatio,
        SeedRatio = 3.5,
        SeedTimeMinutes = 240,
        PreviewPriority = TorrentPreviewPriority.HeadAndTail,
    };

    [Fact]
    public void Snapshot_RoundTripsEveryJobRelevantField()
    {
        var source = Globals();

        var snapshot = TorrentJobOptionsSnapshot.From(source);
        var json = JsonSerializer.Serialize(snapshot);
        var restored = JsonSerializer.Deserialize<TorrentJobOptionsSnapshot>(json);

        Assert.NotNull(restored);
        var target = new TorrentSettings();
        restored!.ApplyTo(target);

        Assert.Equal(source.TorrentLinksAsPayload, target.TorrentLinksAsPayload);
        Assert.Equal(source.KeepFetchedMetadata, target.KeepFetchedMetadata);
        Assert.Equal(source.ReverifyExistingData, target.ReverifyExistingData);
        Assert.Equal(source.FileAllocation, target.FileAllocation);
        Assert.Equal(source.AutoFileAllocationByVolume, target.AutoFileAllocationByVolume);
        Assert.Equal(source.EnablePeerExchange, target.EnablePeerExchange);
        Assert.Equal(source.EnableLocalPeerDiscovery, target.EnableLocalPeerDiscovery);
        Assert.Equal(source.FallbackTrackers, target.FallbackTrackers);
        Assert.Equal(source.ExcludedTrackers, target.ExcludedTrackers);
        Assert.Equal(source.TrackerConnectTimeoutSeconds, target.TrackerConnectTimeoutSeconds);
        Assert.Equal(source.TrackerTimeoutSeconds, target.TrackerTimeoutSeconds);
        Assert.Equal(source.TrackerIntervalSeconds, target.TrackerIntervalSeconds);
        Assert.Equal(source.EncryptionMode, target.EncryptionMode);
        Assert.Equal(source.StallTimeoutSeconds, target.StallTimeoutSeconds);
        Assert.Equal(source.SeedGoal, target.SeedGoal);
        Assert.Equal(source.SeedRatio, target.SeedRatio);
        Assert.Equal(source.SeedTimeMinutes, target.SeedTimeMinutes);
        Assert.Equal(source.PreviewPriority, target.PreviewPriority);
    }

    [Fact]
    public void Snapshot_NeverSerializesLiveOrEngineRestartFields()
    {
        var source = Globals();
        // Noise from Live and Engine-restart scopes: must not leak into the
        // per-job snapshot contract.
        source.OverallDownloadLimitBytes = 4096;
        source.OverallUploadLimitBytes = 4096;
        source.PerTorrentDownloadLimitBytes = 4096;
        source.MaxPeersPerTorrent = 137;
        source.RequestPeerSpeedLimitKbps = 83;
        source.PortMode = TorrentPortMode.Fixed;
        source.FixedTcpPort = 6889;
        source.FixedUdpPort = 6890;
        source.ListenPortMin = 7000;
        source.ListenPortMax = 7099;
        source.EnableDht = false;
        source.EnableDht6 = true;
        source.DisableIpv6 = true;
        source.DiskCacheMegabytes = 64;
        source.ControlFileSaveIntervalSeconds = 120;
        source.SeedDetachFromQueue = false;
        source.BindInterface = "10.10.10.10";
        source.DhtRoutingTableFile = "D:\\tbl\\dht.dat";
        source.ConcurrentTorrents = 9;

        var json = JsonSerializer.Serialize(TorrentJobOptionsSnapshot.From(source));

        Assert.DoesNotContain("OverallDownloadLimitBytes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("OverallUploadLimitBytes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("PerTorrentDownloadLimitBytes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxPeersPerTorrent", json, StringComparison.Ordinal);
        Assert.DoesNotContain("RequestPeerSpeedLimitKbps", json, StringComparison.Ordinal);
        Assert.DoesNotContain("PortMode", json, StringComparison.Ordinal);
        Assert.DoesNotContain("FixedTcpPort", json, StringComparison.Ordinal);
        Assert.DoesNotContain("FixedUdpPort", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ListenPortMin", json, StringComparison.Ordinal);
        Assert.DoesNotContain("EnableDht", json, StringComparison.Ordinal);
        Assert.DoesNotContain("EnableDht6", json, StringComparison.Ordinal);
        Assert.DoesNotContain("DisableIpv6", json, StringComparison.Ordinal);
        Assert.DoesNotContain("DiskCacheMegabytes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ControlFileSaveIntervalSeconds", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SeedDetachFromQueue", json, StringComparison.Ordinal);
        Assert.DoesNotContain("BindInterface", json, StringComparison.Ordinal);
        Assert.DoesNotContain("DhtRoutingTableFile", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ConcurrentTorrents", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyTo_OverwritesOnlySnapshotFields()
    {
        // A job keeps its captured New-torrents values while Live / Engine-restart
        // values flow from the current settings: ApplyTo must not touch them.
        var current = new TorrentSettings
        {
            OverallDownloadLimitBytes = 999,
            MaxPeersPerTorrent = 77,
            FixedTcpPort = 7001,
            DiskCacheMegabytes = 48,
        };

        var snapshot = TorrentJobOptionsSnapshot.From(Globals());
        snapshot.ApplyTo(current);

        Assert.Equal(999, current.OverallDownloadLimitBytes);
        Assert.Equal(77, current.MaxPeersPerTorrent);
        Assert.Equal(7001, current.FixedTcpPort);
        Assert.Equal(48, current.DiskCacheMegabytes);
        Assert.Equal(TorrentSeedGoalMode.UntilRatio, current.SeedGoal);
        Assert.Equal(3.5, current.SeedRatio);
        Assert.True(current.EnableLocalPeerDiscovery);
    }
}
