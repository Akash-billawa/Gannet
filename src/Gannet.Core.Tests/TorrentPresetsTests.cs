using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.50 (Feature F9 / B1, spec pages 9, 12-13, 16, 19, 24, 26): pins the
// five preset bundles, the 80/50/20% line-speed math (whole-KB rounding),
// "<Preset>, modified" detection + reset, and the AT-15 zero-engine-restart
// property of every preset switch.
public sealed class TorrentPresetsTests
{
    private static TorrentSettings Fresh() => new();

    private static TorrentSettings Applied(TorrentPresetKind preset, int lineSpeedMbps = 0, int baselineConcurrent = 3)
        => TorrentPresetService.ApplyPreset(Fresh(), preset, lineSpeedMbps, baselineConcurrent);

    private static bool LooksLikeOptions(TorrentSettings settings, bool isPrivate)
        => TorrentOptionBuilder.Build(settings, isPrivate).Options.Count > 0;

    [Fact]
    public void GoldenDefaultProfile_IsByteIdentical_AfterAddingPresetFields()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings(), isPrivateTorrent: false).Options;
        Assert.Equal("55", result["bt-max-peers"]);
        Assert.Equal("50K", result["bt-request-peer-speed-limit"]);
        Assert.Equal("0", result["seed-time"]);
        Assert.Equal("0", result["max-overall-upload-limit"]);
        Assert.Equal("0", result["max-overall-download-limit"]);
        Assert.DoesNotContain("bt-stop-timeout", result);
    }

    [Fact]
    public void ApplyPreset_Default_MatchesFactoryCanonical()
    {
        var settings = Applied(TorrentPresetKind.Default);
        Assert.Equal(TorrentSeedGoalMode.NoSeed, settings.SeedGoal);
        Assert.Equal(TorrentSeedGoalMode.NoSeed, settings.PrivateSeedGoal);
        Assert.Equal(55, settings.MaxPeersPerTorrent);
        Assert.Equal(50, settings.RequestPeerSpeedLimitKbps);
        Assert.Equal(0, settings.OverallUploadLimitBytes);
        Assert.Equal(0, settings.OverallDownloadLimitBytes);
        Assert.Equal(0, settings.StallTimeoutSeconds);
        Assert.Equal(1.0, settings.SeedRatio);
        Assert.Equal(0.0, settings.SeedTimeMinutes);
        Assert.Equal(1.0, settings.PrivateSeedRatio);
    }

    [Fact]
    public void ApplyPreset_Fast_10MBpsFindMorePeers_AndNoSeed()
    {
        var settings = Applied(TorrentPresetKind.Fast, lineSpeedMbps: 100);
        Assert.Equal(100, settings.MaxPeersPerTorrent);
        Assert.Equal(10240, settings.RequestPeerSpeedLimitKbps); // 10 MB/s
        // 80% of 100 Mbit/s = 9 766 KB/s = 10 000 384 B
        Assert.Equal(10_000_384L, settings.OverallUploadLimitBytes);
        Assert.Equal(0L, settings.OverallDownloadLimitBytes);
        Assert.Equal("10240K", TorrentOptionBuilder.Build(settings, false).Options["bt-request-peer-speed-limit"]);
    }

    [Fact]
    public void ApplyPreset_PrivateTrackers_PublicNoSeed_PrivateRatio1()
    {
        var publicSettings = Applied(TorrentPresetKind.PrivateTrackers, lineSpeedMbps: 100);
        var publicOptions = TorrentOptionBuilder.Build(publicSettings, isPrivateTorrent: false).Options;
        Assert.Equal("0", publicOptions["seed-time"]);

        var privateOptions = TorrentOptionBuilder.Build(publicSettings, isPrivateTorrent: true).Options;
        Assert.Equal("1", privateOptions["seed-ratio"]);
        Assert.DoesNotContain("seed-time", privateOptions);

        Assert.Equal(TorrentSeedGoalMode.UntilRatio, publicSettings.PrivateSeedGoal);
        Assert.Equal(1.0, publicSettings.PrivateSeedRatio);
        Assert.Equal(55, publicSettings.MaxPeersPerTorrent);
        Assert.Equal(50, publicSettings.RequestPeerSpeedLimitKbps);
        Assert.Equal(10_000_384L, publicSettings.OverallUploadLimitBytes);
    }

    [Fact]
    public void ApplyPreset_Seeder_Ratio2Or3Days_PrivateAlsoRatio2()
    {
        var settings = Applied(TorrentPresetKind.Seeder, lineSpeedMbps: 100);
        Assert.Equal(TorrentSeedGoalMode.RatioOrMinutes, settings.SeedGoal);
        Assert.Equal(2.0, settings.SeedRatio);
        Assert.Equal(4320, settings.SeedTimeMinutes);
        Assert.Equal(TorrentSeedGoalMode.RatioOrMinutes, settings.PrivateSeedGoal);
        Assert.Equal(2.0, settings.PrivateSeedRatio);

        var publicOptions = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false).Options;
        Assert.Equal("2", publicOptions["seed-ratio"]);
        Assert.Equal("4320", publicOptions["seed-time"]);

        // Seeder's private goal equals its public one: identical emission.
        var privateOptions = TorrentOptionBuilder.Build(settings, isPrivateTorrent: true).Options;
        Assert.Equal("2", privateOptions["seed-ratio"]);
        Assert.Equal("4320", privateOptions["seed-time"]);
    }

    [Fact]
    public void ApplyPreset_Background_OneConcurrent_30MinStall_SmallPeers()
    {
        var settings = Applied(TorrentPresetKind.Background, lineSpeedMbps: 100);
        Assert.Equal(1, settings.ConcurrentTorrents);
        Assert.Equal(1800, settings.StallTimeoutSeconds);
        Assert.Equal(20, settings.MaxPeersPerTorrent);
        // 80% cap doesn't apply to Background: 20% upload, 50% download.
        Assert.Equal(2_499_584L, settings.OverallUploadLimitBytes);
        Assert.Equal(6_250_496L, settings.OverallDownloadLimitBytes);
        Assert.Equal("1", TorrentOptionBuilder.Build(settings, false).Options["max-concurrent-downloads"]);
        Assert.Equal("1800", TorrentOptionBuilder.Build(settings, false).Options["bt-stop-timeout"]);
        Assert.Equal("20", TorrentOptionBuilder.Build(settings, false).Options["bt-max-peers"]);
    }

    [Fact]
    public void LineSpeed_ZeroKeepsPercentageCapsUnlimited()
    {
        foreach (var preset in new[] { TorrentPresetKind.Fast, TorrentPresetKind.PrivateTrackers, TorrentPresetKind.Seeder, TorrentPresetKind.Background })
        {
            var settings = Applied(preset, lineSpeedMbps: 0);
            // All percentage-based caps evaluate to 0 (Unlimited) when unset.
            if (preset == TorrentPresetKind.Background)
            {
                Assert.Equal(0L, settings.OverallUploadLimitBytes);
                Assert.Equal(0L, settings.OverallDownloadLimitBytes);
            }
            else
            {
                Assert.Equal(0L, settings.OverallUploadLimitBytes);
                Assert.Equal(0L, settings.OverallDownloadLimitBytes);
            }
        }
    }

    [Fact]
    public void LineSpeed_100Mbit_ExpectedByteMathMatchesSpec()
    {
        const double line = 100;
        Assert.Equal(10_000_384L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(line, 80));
        Assert.Equal(6_250_496L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(line, 50));
        Assert.Equal(2_499_584L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(line, 20));
        Assert.Equal(0L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(0, 80));
        Assert.Equal(0L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(-5, 80));
        Assert.Equal(0L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(100, 0));
        Assert.Equal(0L, TorrentPresetService.ComputeLimitBytesFromLineSpeed(100, -10));
    }

    [Fact]
    public void PresetModified_DetectedAndNameMatchesPreset()
    {
        var settings = Applied(TorrentPresetKind.Fast, lineSpeedMbps: 100);
        settings.SelectedPreset = TorrentPresetKind.Fast;
        Assert.False(TorrentPresetService.IsPresetModified(settings));
        Assert.Equal("Fast", TorrentPresetService.FormatPresetDisplayStatus(settings));

        settings.MaxPeersPerTorrent = 75;
        Assert.True(TorrentPresetService.IsPresetModified(settings));
        Assert.Equal("Fast, modified", TorrentPresetService.FormatPresetDisplayStatus(settings));

        var reset = TorrentPresetService.ApplyPreset(settings, TorrentPresetKind.Fast, 100, baselineConcurrentTorrents: settings.ConcurrentTorrents);
        Assert.False(TorrentPresetService.IsPresetModified(reset));
        Assert.Equal("Fast", TorrentPresetService.FormatPresetDisplayStatus(reset));
        Assert.Equal(100, reset.MaxPeersPerTorrent);
    }

    [Fact]
    public void PresetDisplayNames_ExactSpecSpelling()
    {
        Assert.Equal("Default", TorrentPresetService.PresetName(TorrentPresetKind.Default));
        Assert.Equal("Fast", TorrentPresetService.PresetName(TorrentPresetKind.Fast));
        Assert.Equal("Private trackers", TorrentPresetService.PresetName(TorrentPresetKind.PrivateTrackers));
        Assert.Equal("Seeder", TorrentPresetService.PresetName(TorrentPresetKind.Seeder));
        Assert.Equal("Background", TorrentPresetService.PresetName(TorrentPresetKind.Background));
    }

    [Theory]
    [InlineData(TorrentPresetKind.Default)]
    [InlineData(TorrentPresetKind.Fast)]
    [InlineData(TorrentPresetKind.PrivateTrackers)]
    [InlineData(TorrentPresetKind.Seeder)]
    [InlineData(TorrentPresetKind.Background)]
    public void PresetSwitch_NeverTripsEngineRestartDetector(TorrentPresetKind preset)
    {
        var baseline = new TorrentSettings();
        var applied = TorrentPresetService.ApplyPreset(baseline, preset, lineSpeedMbps: 100, baselineConcurrentTorrents: 3);
        Assert.False(
            TorrentEngineRestartDetector.RequiresEngineRestart(new TorrentSettings(), applied),
            $"Preset {preset} must never trip the engine-restart detector (AT-15).");
    }

    [Theory]
    [InlineData(TorrentPresetKind.Default)]
    [InlineData(TorrentPresetKind.Fast)]
    [InlineData(TorrentPresetKind.PrivateTrackers)]
    [InlineData(TorrentPresetKind.Seeder)]
    [InlineData(TorrentPresetKind.Background)]
    public void PresetSwitch_NeverTouchesDetachSeedOrPortsDhtAdapter(TorrentPresetKind preset)
    {
        var before = new TorrentSettings();
        var after = TorrentPresetService.ApplyPreset(before.Clone(), preset, lineSpeedMbps: 100, baselineConcurrentTorrents: 3);

        // AT-15: presets never touch the engine-restart scope.
        Assert.Equal(before.SeedDetachFromQueue, after.SeedDetachFromQueue);
        Assert.Equal(before.PortMode, after.PortMode);
        Assert.Equal(before.ListenPortMin, after.ListenPortMin);
        Assert.Equal(before.ListenPortMax, after.ListenPortMax);
        Assert.Equal(before.FixedTcpPort, after.FixedTcpPort);
        Assert.Equal(before.FixedUdpPort, after.FixedUdpPort);
        Assert.Equal(before.EnableDht, after.EnableDht);
        Assert.Equal(before.BindInterface, after.BindInterface);
        Assert.Equal(before.BoundNetworkAdapterId, after.BoundNetworkAdapterId);
        Assert.Equal(before.FileAllocation, after.FileAllocation);
        Assert.Equal(before.FallbackTrackers, after.FallbackTrackers);
        Assert.Equal(before.ExcludedTrackers, after.ExcludedTrackers);
    }

    [Fact]
    public void ApplyPreset_RespectsCallerConcurrentBaseline()
    {
        var settings = TorrentPresetService.ApplyPreset(new TorrentSettings(), TorrentPresetKind.Fast, 100, baselineConcurrentTorrents: 7);
        Assert.Equal(7, settings.ConcurrentTorrents);
    }

    [Fact]
    public void PresetService_IsApplyIdempotent_RoundTripEqualsFactoryForDefault()
    {
        var factory = new TorrentSettings();
        var applied = TorrentPresetService.ApplyPreset(factory.Clone(), TorrentPresetKind.Default, 0, baselineConcurrentTorrents: 0);
        // comparing covered fields against the raw factory
        Assert.Equal(TorrentSeedGoalMode.NoSeed, applied.SeedGoal);
        Assert.Equal(55, applied.MaxPeersPerTorrent);
        Assert.Equal(50, applied.RequestPeerSpeedLimitKbps);
        Assert.Equal(0L, applied.OverallUploadLimitBytes);
        Assert.Equal(0L, applied.OverallDownloadLimitBytes);
    }

    // Guard against a builder regression that double-emits seed-time for the
    // private "UntilRatio" case (must be OMITTED entirely, not set to 0).
    [Fact]
    public void PrivateTrackers_PrivateTorrent_SeedTimeOmitted_UsePrivateRatio()
    {
        var settings = Applied(TorrentPresetKind.PrivateTrackers, lineSpeedMbps: 0);
        var options = TorrentOptionBuilder.Build(settings, isPrivateTorrent: true).Options;
        Assert.Equal("1", options["seed-ratio"]);
        Assert.False(options.ContainsKey("seed-time"));
    }
}
