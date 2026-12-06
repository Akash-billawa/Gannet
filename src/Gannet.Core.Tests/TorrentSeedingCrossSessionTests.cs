using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.69 - root-cause seams for the TASK 0.68 live reproduction failure.
public sealed class TorrentSeedingCrossSessionTests
{
    [Fact]
    public void CompletedSizeWhileActiveSeeder_MustRemainSeeding()
    {
        Assert.True(TorrentSeedingLifecycle.MustRemainSeeding("active", true, 614_400, 614_400));
        Assert.False(TorrentSeedingLifecycle.MustRemainSeeding("active", false, 614_400, 614_400));
        Assert.False(TorrentSeedingLifecycle.MustRemainSeeding("complete", true, 614_400, 614_400));
        Assert.False(TorrentSeedingLifecycle.MustRemainSeeding("active", true, 100, 614_400));
    }

    [Fact]
    public void UploadedBytesSpanSessions()
    {
        const long prior = 2_000_000;
        const long currentFreshEngine = 0; // aria2 resets each new session
        Assert.Equal(2_000_000, TorrentSeedingLifecycle.RollUploadedIntoPrior(prior, currentFreshEngine));
        Assert.Equal(2_500_000, TorrentSeedingLifecycle.RollUploadedIntoPrior(prior, 500_000));
        var ratio = TorrentSeedingLifecycle.ComputeShareRatioAcrossSessions(prior, currentFreshEngine, 1_000_000);
        Assert.Equal(2.0, ratio, 9);
    }

    [Fact]
    public void ZeroCompletedBytesStillCountsAsDone_EvenWithPriorUploads()
    {
        Assert.True(TorrentSeedingLifecycle.IsRatioGoalMet(2_000_000, 0, 2.0));
        var ratio = TorrentSeedingLifecycle.ComputeShareRatioAcrossSessions(2_000_000, 0, 0);
        Assert.Equal(0.0, ratio);
        Assert.False(double.IsNaN(ratio) || double.IsInfinity(ratio));
    }

    [Fact]
    public void NoStrayTorrentSidecar_OptionIsSetOnPayloadJobs()
    {
        // Seam 3: the per-job option map already sets rpc-save-upload-metadata=false,
        // so aria2 never writes <sha1>.torrent beside the payload. Golden
        // TorrentOptionBuilder.Build maps stay byte-identical (full suite).
        var source = System.IO.File.ReadAllText(
            System.IO.Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Gannet.Shell", "DownloadManager.cs"));
        Assert.Contains("map[\"rpc-save-upload-metadata\"] = \"false\";", source);
    }
}
