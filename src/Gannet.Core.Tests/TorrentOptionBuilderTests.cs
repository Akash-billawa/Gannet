using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentOptionBuilderTests
{
    [Fact]
    public void DefaultProfileReproducesTodayOptions()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings());

        Assert.Empty(result.ValidationErrors);
        Assert.Equal("mem", result.Options["follow-torrent"]);
        Assert.Equal("true", result.Options["bt-save-metadata"]);
        Assert.Equal("none", result.Options["file-allocation"]);
        Assert.Equal("6881-6999", result.Options["listen-port"]);
        Assert.Equal("6881-6999", result.Options["dht-listen-port"]);
        Assert.Equal("true", result.Options["enable-dht"]);
        Assert.Equal("false", result.Options["enable-dht6"]);
        Assert.Equal("true", result.Options["enable-peer-exchange"]);
        Assert.Equal("false", result.Options["bt-enable-lpd"]);
        Assert.Equal("55", result.Options["bt-max-peers"]);
        Assert.Equal("50K", result.Options["bt-request-peer-speed-limit"]);
        Assert.Equal("60", result.Options["bt-tracker-connect-timeout"]);
        Assert.Equal("false", result.Options["bt-require-crypto"]);
        Assert.Equal("plain", result.Options["bt-min-crypto-level"]);
        Assert.Equal("0", result.Options["max-overall-download-limit"]);
        Assert.Equal("0", result.Options["max-overall-upload-limit"]);
        Assert.Equal("0", result.Options["max-upload-limit"]);
        Assert.Equal("0", result.Options["max-download-limit"]);
        Assert.Equal("0", result.Options["seed-time"]);
        Assert.False(result.Options.ContainsKey("seed-ratio"));
        Assert.Equal("true", result.Options["bt-detach-seed-only"]);
        Assert.Equal("60", result.Options["auto-save-interval"]);
        Assert.Equal("16", result.Options["disk-cache"]);
    }

    [Fact]
    public void TimeOnlySeedingSendsZeroRatio()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.ForMinutes,
            SeedTimeMinutes = 30
        });

        Assert.Equal("30", result.Options["seed-time"]);
        Assert.Equal("0.0", result.Options["seed-ratio"]);
    }

    [Fact]
    public void RatioOnlySeedingOmitsTimeBound()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 2.5
        });

        Assert.Equal("2.5", result.Options["seed-ratio"]);
        // Omission vs zero is significant: seed-time=0 would stop seeding
        // immediately (aria2 ends seeding when any bound is met).
        Assert.DoesNotContain(result.Options.Keys, k => k == "seed-time");
    }

    [Fact]
    public void UntilStoppedSendsZeroRatioAndOmitsTimeBound()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilStopped
        });

        Assert.Equal("0.0", result.Options["seed-ratio"]);
        // seed-time=0 would degrade this mode to "Don't seed" (aria2 ends
        // seeding when any bound is met); the time bound must be omitted.
        Assert.DoesNotContain(result.Options.Keys, k => k == "seed-time");
    }

    [Fact]
    public void PublicTorrentSendsMultipleFallbackTiersAsOneCommaSeparatedList()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            FallbackTrackers = "udp://a.example/announce,udp://b.example/announce"
        });

        Assert.Equal("udp://a.example/announce,udp://b.example/announce", result.Options["bt-tracker"]);
    }

    [Fact]
    public void PublicTorrentSendsExclusionsUnchanged()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            ExcludedTrackers = "udp://a.example/announce,udp://b.example/announce"
        });

        Assert.Equal("udp://a.example/announce,udp://b.example/announce", result.Options["bt-exclude-tracker"]);
    }

    [Fact]
    public void PrivateTorrentSuppressesDhtPerSettingsEvenUnderGlobalDht()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            EnableDht = true,
            EnableDht6 = true,
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        }, isPrivateTorrent: true);

        Assert.Equal("false", result.Options["enable-dht"]);
        Assert.Equal("false", result.Options["enable-dht6"]);
        Assert.Equal("false", result.Options["enable-peer-exchange"]);
        Assert.Equal("false", result.Options["bt-enable-lpd"]);
    }

    [Fact]
    public void PublicTorrentRetainsDhtPerSettings()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            EnableDht = true,
            EnableDht6 = true,
            EnablePeerExchange = true,
            EnableLocalPeerDiscovery = true
        }, isPrivateTorrent: false);

        Assert.Equal("true", result.Options["enable-dht"]);
        Assert.Equal("true", result.Options["enable-dht6"]);
        Assert.Equal("true", result.Options["enable-peer-exchange"]);
        Assert.Equal("true", result.Options["bt-enable-lpd"]);
    }

    [Fact]
    public void PrivateTorrentOmitsInjectedTrackers()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            FallbackTrackers = "udp://tracker.example/announce",
            ExcludedTrackers = "udp://excluded.example/announce"
        }, isPrivateTorrent: true);

        Assert.False(result.Options.ContainsKey("bt-tracker"));
        Assert.False(result.Options.ContainsKey("bt-exclude-tracker"));
    }

    [Fact]
    public void PublicTorrentIncludesFirstFallbackTracker()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings
        {
            FallbackTrackers = "udp://a.example/announce,udp://b.example/announce"
        });

        Assert.Equal("udp://a.example/announce,udp://b.example/announce", result.Options["bt-tracker"]);
    }

    [Fact]
    public void EncryptionModesMapCorrectly()
    {
        var allowed = TorrentOptionBuilder.Build(new TorrentSettings
        {
            EncryptionMode = TorrentEncryptionMode.LegacyAllowed
        });
        var obfuscated = TorrentOptionBuilder.Build(new TorrentSettings
        {
            EncryptionMode = TorrentEncryptionMode.RequireObfuscation
        });
        var encrypted = TorrentOptionBuilder.Build(new TorrentSettings
        {
            EncryptionMode = TorrentEncryptionMode.RequireEncryptedPayload
        });

        Assert.Equal("false", allowed.Options["bt-require-crypto"]);
        Assert.Equal("plain", allowed.Options["bt-min-crypto-level"]);

        Assert.Equal("true", obfuscated.Options["bt-require-crypto"]);
        Assert.Equal("plain", obfuscated.Options["bt-min-crypto-level"]);

        Assert.Equal("true", encrypted.Options["bt-require-crypto"]);
        Assert.Equal("arc4", encrypted.Options["bt-min-crypto-level"]);
    }

    [Fact]
    public void PresetFastChangesExpectedLiveAndNewTorrentValues()
    {
        var settings = new TorrentSettings
        {
            MaxPeersPerTorrent = 100,
            RequestPeerSpeedLimitKbps = 10 * 1024,
            OverallUploadLimitBytes = 1024
        };

        var result = TorrentOptionBuilder.Build(settings);

        Assert.Equal("100", result.Options["bt-max-peers"]);
        Assert.Equal("10240K", result.Options["bt-request-peer-speed-limit"]);
        Assert.Equal("1024", result.Options["max-overall-upload-limit"]);
    }

    [Fact]
    public void PresetBackgroundChangesExpectedValues()
    {
        var settings = new TorrentSettings
        {
            OverallDownloadLimitBytes = 50 * 1024 * 1024,
            StallTimeoutSeconds = 30 * 60
        };

        var result = TorrentOptionBuilder.Build(settings);

        Assert.Equal((50 * 1024 * 1024).ToString(), result.Options["max-overall-download-limit"]);
        Assert.Equal("1800", result.Options["bt-stop-timeout"]);
    }

    [Fact]
    public void PresetSeederChangesExpectedValues()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 2.0,
            OverallUploadLimitBytes = 80 * 1024 * 1024,
            SeedDetachFromQueue = true
        };

        var result = TorrentOptionBuilder.Build(settings);

        Assert.Equal("2", result.Options["seed-ratio"]);
        Assert.False(result.Options.ContainsKey("seed-time")); // UntilRatio omits the time bound
        Assert.Equal((80 * 1024 * 1024).ToString(), result.Options["max-overall-upload-limit"]);
        Assert.Equal("true", result.Options["bt-detach-seed-only"]);
    }

    [Fact]
    public void PresetPrivateTrackersLocksTrackersForPrivateTorrent()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 1.0,
            FallbackTrackers = "udp://tracker.example/announce"
        };

        var result = TorrentOptionBuilder.Build(settings, isPrivateTorrent: true);

        Assert.Equal("1", result.Options["seed-ratio"]);
        Assert.False(result.Options.ContainsKey("bt-tracker"));
        Assert.False(result.Options.ContainsKey("bt-exclude-tracker"));
    }

    [Fact]
    public void PresetDefaultIsBaseline()
    {
        var settings = new TorrentSettings();
        var result = TorrentOptionBuilder.Build(settings);

        Assert.Equal("mem", result.Options["follow-torrent"]);
        Assert.Equal("true", result.Options["enable-dht"]);
        Assert.Equal("55", result.Options["bt-max-peers"]);
        Assert.Equal("0", result.Options["seed-time"]);
        Assert.False(result.Options.ContainsKey("seed-ratio"));
    }
}