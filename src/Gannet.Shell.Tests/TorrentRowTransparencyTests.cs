using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class TorrentRowTransparencyTests
{
    private static DownloadRow TorrentRow(bool isPrivate = false) => new()
    {
        StreamType = "torrent",
        Url = "magnet:?xt=urn:btih:" + new string('a', 40),
        Category = "Video",
        TorrentIsPrivate = isPrivate,
        TorrentInfoHash = new string('a', 40),
    };

    [Fact]
    public void MagnetRow_IdentityIsKindAndPrivacy_NotRawUriScheme()
    {
        var row = TorrentRow(isPrivate: true);

        Assert.Equal("Magnet  ·  Private  ·  Video", row.IdentityMetaText);
        Assert.True(row.ShowPrivateBadge);
        Assert.DoesNotContain("magnet:?", row.IdentityMetaText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LocalTorrentRow_IdentitySaysTorrent()
    {
        var row = new DownloadRow
        {
            StreamType = "torrent",
            Url = @"C:\Downloads\fixture.torrent",
            Category = "General"
        };

        Assert.Equal("Torrent  ·  General", row.IdentityMetaText);
        Assert.False(row.ShowPrivateBadge);
    }

    [Fact]
    public void SeedingRow_ShowsUploadRatioGoalSwarmAndDuration()
    {
        var row = TorrentRow();
        row.TargetPath = @"C:\Downloads\fixture.bin";
        row.NoteProgress(0, 1000);
        row.TorrentJobOptionsSnapshotJson = JsonSerializer.Serialize(new TorrentJobOptionsSnapshot
        {
            SeedGoal = TorrentSeedGoalMode.UntilRatio,
            SeedRatio = 2.0
        });
        row.State = DownloadState.Running;
        row.SetTorrentSeeding();
        row.NoteTorrentSwarm(1_572_864, 0, 500, 12, 48);

        Assert.True(row.IsSeeding);
        Assert.Contains("UL 1.5 MB/s", row.TorrentTelemetryText);
        Assert.Contains("ratio 0.50 / ratio 2.00", row.TorrentTelemetryText);
        Assert.Contains("12 seeds", row.TorrentTelemetryText);
        Assert.Contains("48 peers", row.TorrentTelemetryText);
        Assert.Contains("seeding", row.TorrentTelemetryText, StringComparison.OrdinalIgnoreCase);
        Assert.True(row.ShowTorrentTelemetry);
        Assert.StartsWith("UL 1.5 MB/s", row.TelemetryPrimaryText);
    }

    [Fact]
    public void NonSeedingTorrent_DoesNotClaimSeedingDuration()
    {
        var row = TorrentRow();
        row.TargetPath = @"C:\Downloads\fixture.bin";
        row.NoteProgress(0, 1000);
        row.State = DownloadState.Running;
        row.NoteTorrentSwarm(0, 700_000, 0, 3, 10);

        Assert.DoesNotContain("seeding", row.TorrentTelemetryText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("3 seeds", row.TorrentTelemetryText);
        Assert.Equal("3 seeds · 10 peers", row.TorrentSwarmText);
    }

    [Theory]
    [InlineData("Seeding", DownloadState.Seeding, true)]
    [InlineData("Seeding", DownloadState.Running, false)]
    [InlineData("Finished", DownloadState.Seeding, false)]
    [InlineData("Finished", DownloadState.Completed, true)]
    [InlineData("Unfinished", DownloadState.Seeding, true)]
    [InlineData("Downloading", DownloadState.Seeding, false)]
    public void StatusFilter_SeedingIsItsOwnSegment(string filter, DownloadState state, bool expected)
        => Assert.Equal(expected, DownloadStatusFilter.Matches(filter, state));

    [Fact]
    public void SwarmTelemetry_DoesNotLeakBetweenRows()
    {
        var a = TorrentRow();
        var b = TorrentRow();
        a.NoteTorrentSwarm(100, 0, 0, 1, 2);
        b.NoteTorrentSwarm(0, 0, 0, 0, 0);

        Assert.Equal(1, a.TorrentSeeders);
        Assert.Equal(0, b.TorrentSeeders);
        Assert.Equal("--", b.TorrentUploadText);
    }
}
