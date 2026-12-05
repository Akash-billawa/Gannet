using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentSettingsValidatorTests
{
    [Fact]
    public void DefaultsAreValid()
    {
        var result = TorrentSettingsValidator.Validate(new TorrentSettings());
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Fact]
    public void RejectsMalformedTracker()
    {
        var settings = new TorrentSettings { FallbackTrackers = "http://ok.example/announce,ftp://bad.example/announce" };
        var result = TorrentSettingsValidator.Validate(settings);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("http, https or udp"));
    }

    [Fact]
    public void RejectsInvertedPortRange()
    {
        var settings = new TorrentSettings { ListenPortMin = 7000, ListenPortMax = 6881 };
        var result = TorrentSettingsValidator.Validate(settings);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("minimum cannot be greater"));
    }

    [Fact]
    public void RejectsRatioOnlyWhenRatioIsZero()
    {
        var settings = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.UntilRatio, SeedRatio = 0 };
        var result = TorrentSettingsValidator.Validate(settings);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void MigrationLeavesSchemaVersionAtLeastOne()
    {
        var migrated = TorrentSettingsValidator.Migration(new TorrentSettings { SchemaVersion = 0 });
        Assert.Equal(1, migrated.SchemaVersion);
    }
}