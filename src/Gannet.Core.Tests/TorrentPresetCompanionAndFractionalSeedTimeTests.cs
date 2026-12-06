using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.67 - deep spec fidelity audit (12 Nov 2026 spec):
//   * Presets, bullet 6: switching presets never touches an Engine-restart
//     setting. The Seeder companion ask is DESCRIBED by a pure helper, never
//     applied silently by ApplyPreset.
//   * Seeding, bullet 1: seed-time accepts fractional minutes (0.5 => 30 s)
//     while whole numbers keep the legacy byte-identical spelling.
public sealed class TorrentPresetCompanionAndFractionalSeedTimeTests
{
    static TorrentSettings Settings(TorrentPresetKind preset, bool detach) => new()
    {
        SelectedPreset = preset,
        SeedDetachFromQueue = detach,
        SeedGoal = TorrentSeedGoalMode.RatioOrMinutes,
        SeedRatio = 2.0,
        SeedTimeMinutes = 4320
    };

    // ---- Clause A: companion recommendation (never a silent mutation) -------

    [Fact]
    public void SeederWithDetachOff_DescribesCompanionAsk_WithoutMutating()
    {
        var settings = Settings(TorrentPresetKind.Seeder, detach: false);
        var rec = TorrentPresetService.GetCompanionRecommendation(TorrentPresetKind.Seeder, settings);

        Assert.NotNull(rec);
        Assert.Equal(nameof(TorrentSettings.SeedingDoesNotUseQueueSlot), rec!.SettingKey);
        Assert.Equal("Turn on", rec.ActionLabel);
        Assert.Equal(
            "The Seeder preset works best with \u201cSeeding does not use a queue slot\u201d enabled (requires an engine restart). Turn it on?",
            rec.PromptMessage);
        // The pure helper must never flip the engine-restart setting.
        Assert.False(settings.SeedingDoesNotUseQueueSlot);
        Assert.False(settings.SeedDetachFromQueue);
    }

    [Fact]
    public void SeederWithDetachOn_NoAsk()
    {
        Assert.Null(TorrentPresetService.GetCompanionRecommendation(
            TorrentPresetKind.Seeder, Settings(TorrentPresetKind.Seeder, detach: true)));
    }

    [Theory]
    [InlineData(TorrentPresetKind.Default)]
    [InlineData(TorrentPresetKind.Fast)]
    [InlineData(TorrentPresetKind.PrivateTrackers)]
    [InlineData(TorrentPresetKind.Background)]
    public void OtherPresets_NeverAsk(TorrentPresetKind preset)
    {
        Assert.Null(TorrentPresetService.GetCompanionRecommendation(preset, Settings(preset, detach: false)));
    }

    [Fact]
    public void ApplyPreset_Seeder_NeverTouchesEngineRestartSetting()
    {
        foreach (var initial in new[] { false, true })
        {
            var settings = Settings(TorrentPresetKind.Default, detach: initial);
            TorrentPresetService.ApplyPreset(settings, TorrentPresetKind.Seeder, 100);
            Assert.Equal(initial, settings.SeedDetachFromQueue);
            Assert.Equal(initial, settings.SeedingDoesNotUseQueueSlot);
            Assert.Equal(TorrentPresetKind.Seeder, settings.SelectedPreset);
            Assert.Equal(4320, settings.SeedTimeMinutes); // Seeder preset 3 days
        }
    }

    [Fact]
    public void CompanionAlias_IgnoredByJson_GoldenShapeUnchanged()
    {
        var json = JsonSerializer.Serialize(Settings(TorrentPresetKind.Seeder, detach: false));
        Assert.DoesNotContain("SeedingDoesNotUseQueueSlot", json);
        Assert.Contains("SeedDetachFromQueue", json);
    }

    // ---- Clause B: fractional seed-time ------------------------------------

    [Fact]
    public void ForMinutes_FractionalHalfMinute_EmitsSeedTime0_5()
    {
        var settings = Settings(TorrentPresetKind.Default, detach: true);
        settings.SeedGoal = TorrentSeedGoalMode.ForMinutes;
        settings.SeedTimeMinutes = 0.5;

        var result = TorrentOptionBuilder.Build(settings);
        Assert.Empty(result.ValidationErrors);
        Assert.Equal("0.5", result.Options["seed-time"]);
        Assert.Equal("0.0", result.Options["seed-ratio"]);
    }

    [Fact]
    public void RatioOrMinutes_FractionalSeedTime_EmitsBothOptionals()
    {
        var settings = Settings(TorrentPresetKind.Default, detach: true);
        settings.SeedRatio = 1.5;
        settings.SeedTimeMinutes = 0.5;

        var result = TorrentOptionBuilder.Build(settings);
        Assert.Empty(result.ValidationErrors);
        Assert.Equal("0.5", result.Options["seed-time"]);
        Assert.Equal("1.5", result.Options["seed-ratio"]);
    }

    [Theory]
    [InlineData(4320, "4320")]
    [InlineData(30, "30")]
    [InlineData(10, "10")]
    public void WholeMinutes_KeepLegacySpelling(double minutes, string expected)
    {
        Assert.Equal(expected, TorrentOptionBuilder.FormatSeedTimeMinutes(minutes));
        var settings = Settings(TorrentPresetKind.Default, detach: true);
        settings.SeedGoal = TorrentSeedGoalMode.ForMinutes;
        settings.SeedTimeMinutes = minutes;
        Assert.Equal(expected, TorrentOptionBuilder.Build(settings).Options["seed-time"]);
    }

    [Theory]
    [InlineData(double.NaN, "0")]
    [InlineData(double.PositiveInfinity, "0")]
    [InlineData(double.NegativeInfinity, "0")]
    [InlineData(-5, "0")]
    public void InvalidMinutes_ClampToZero(double minutes, string expected)
        => Assert.Equal(expected, TorrentOptionBuilder.FormatSeedTimeMinutes(minutes));

    [Fact]
    public void PerTorrentOverride_FractionalMinutes_RoundTripsAndEmits()
    {
        var original = new TorrentPerTorrentOverrides
        {
            SeedGoal = TorrentSeedGoalMode.ForMinutes,
            SeedTimeMinutes = 0.5
        };
        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<TorrentPerTorrentOverrides>(json);

        Assert.NotNull(restored);
        Assert.Equal(0.5, restored!.SeedTimeMinutes);
        var result = TorrentOptionBuilder.Build(
            Settings(TorrentPresetKind.Default, detach: true), overrides: restored);
        Assert.Equal("0.5", result.Options["seed-time"]);
        Assert.Equal("0.0", result.Options["seed-ratio"]);
    }
}
