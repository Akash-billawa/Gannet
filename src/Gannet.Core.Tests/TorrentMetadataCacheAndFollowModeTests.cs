using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.70: pins the 90-day metadata-cache eviction pass (spec overload),
// the three-state follow-torrent mapping (true / false / mem) with the AT-01
// golden default preserved, and the one-time unlimited-upload seeding hint
// (Safety Invariant 8).
public sealed class TorrentMetadataCacheAndFollowModeTests : IDisposable
{
    private readonly string _dir;

    public TorrentMetadataCacheAndFollowModeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-070-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private const string HashA = "1111111111111111111111111111111111111111";
    private const string HashB = "2222222222222222222222222222222222222222";
    private const string HashC = "3333333333333333333333333333333333333333";

    private string Seed(string hash, DateTime lastWriteUtc, DateTime? lastAccessUtc = null)
    {
        var path = Path.Combine(_dir, hash + ".torrent");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        File.SetLastAccessTimeUtc(path, lastAccessUtc ?? lastWriteUtc);
        return path;
    }

    private static IReadOnlySet<string> NoActive() =>
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // ---- Clause A: 90-day unused entry eviction ---------------------------

    [Fact]
    public void SpecPrune_91DayOldUnreferenced_IsEvicted()
    {
        var now = DateTime.UtcNow;
        var path = Seed(HashA, now.AddDays(-91));

        var r = MetadataCacheCleaner.PruneUnusedEntries(_dir, NoActive(), now, 90);

        Assert.Equal(1, r.ScannedCount);
        Assert.Equal(1, r.EvictedCount);
        Assert.Equal(new[] { HashA + ".torrent" }, r.EvictedFiles);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void SpecPrune_89DayOld_IsKept()
    {
        var now = DateTime.UtcNow;
        var path = Seed(HashB, now.AddDays(-89));

        var r = MetadataCacheCleaner.PruneUnusedEntries(_dir, NoActive(), now, 90);

        Assert.Equal(0, r.EvictedCount);
        Assert.Empty(r.EvictedFiles);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void SpecPrune_120DayOldButActive_IsKept()
    {
        var now = DateTime.UtcNow;
        var path = Seed(HashC, now.AddDays(-120));
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HashC.ToUpperInvariant() };

        var r = MetadataCacheCleaner.PruneUnusedEntries(_dir, active, now, 90);

        Assert.Equal(0, r.EvictedCount);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void SpecPrune_UsesMaxOfWriteAndAccessTime()
    {
        var now = DateTime.UtcNow;
        // Write is stale but access is fresh -> the entry is still in use.
        var path = Seed(HashA, now.AddDays(-200), now.AddDays(-2));

        var r = MetadataCacheCleaner.PruneUnusedEntries(_dir, NoActive(), now, 90);

        Assert.Equal(0, r.EvictedCount);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void TouchCacheEntry_RefreshesTimestamp_SoEntrySurvives()
    {
        var now = DateTime.UtcNow;
        var path = Seed(HashA, now.AddDays(-91));

        MetadataCacheCleaner.TouchCacheEntry(path, now);
        var r = MetadataCacheCleaner.PruneUnusedEntries(_dir, NoActive(), now, 90);

        Assert.Equal(0, r.EvictedCount);
        Assert.True(File.Exists(path));
        Assert.Equal(now, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void TouchCacheEntry_MissingFile_IsNoOp()
    {
        var ex = Record.Exception(() =>
            MetadataCacheCleaner.TouchCacheEntry(Path.Combine(_dir, "absent.torrent"), DateTime.UtcNow));
        Assert.Null(ex);
    }

    [Fact]
    public void SpecPrune_MissingDirectory_ReturnsEmpty()
    {
        var r = MetadataCacheCleaner.PruneUnusedEntries(
            Path.Combine(_dir, "nope"), NoActive(), DateTime.UtcNow, 90);
        Assert.Equal(0, r.ScannedCount);
        Assert.Equal(0, r.EvictedCount);
        Assert.Empty(r.EvictedFiles);
    }

    // ---- Clause B: three-state follow-torrent ------------------------------

    [Theory]
    [InlineData(TorrentLinkFollowMode.Payload, "true")]
    [InlineData(TorrentLinkFollowMode.TorrentFileOnly, "false")]
    [InlineData(TorrentLinkFollowMode.PayloadInMemory, "mem")]
    public void ToAria2Value_MapsAllThreeModes(TorrentLinkFollowMode mode, string expected)
        => Assert.Equal(expected, mode.ToAria2Value());

    [Fact]
    public void OptionBuilder_FactoryDefault_KeepsGoldenMem()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings());

        Assert.Equal("mem", result.Options["follow-torrent"]);
        Assert.Equal("true", result.Options["bt-save-metadata"]);
    }

    [Fact]
    public void OptionBuilder_ExplicitPayload_EmitsTrue()
    {
        var s = new TorrentSettings { LinkFollowMode = TorrentLinkFollowMode.Payload };
        Assert.Equal("true", TorrentOptionBuilder.Build(s).Options["follow-torrent"]);
    }

    [Fact]
    public void OptionBuilder_TorrentFileOnly_EmitsFalse()
    {
        var s = new TorrentSettings { LinkFollowMode = TorrentLinkFollowMode.TorrentFileOnly };
        Assert.Equal("false", TorrentOptionBuilder.Build(s).Options["follow-torrent"]);
        Assert.False(s.TorrentLinksAsPayload);
    }

    [Fact]
    public void OptionBuilder_PayloadInMemory_EmitsMem()
    {
        var s = new TorrentSettings { LinkFollowMode = TorrentLinkFollowMode.PayloadInMemory };
        Assert.Equal("mem", TorrentOptionBuilder.Build(s).Options["follow-torrent"]);
        Assert.True(s.TorrentLinksAsPayload);
    }

    [Theory]
    [InlineData(TorrentLinkFollowMode.Payload)]
    [InlineData(TorrentLinkFollowMode.TorrentFileOnly)]
    [InlineData(TorrentLinkFollowMode.PayloadInMemory)]
    public void LinkFollowMode_SurvivesJsonRoundTrip(TorrentLinkFollowMode mode)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            new TorrentSettings { LinkFollowMode = mode }, System.Text.Json.JsonSerializerOptions.Default);
        var restored = System.Text.Json.JsonSerializer.Deserialize<TorrentSettings>(
            json, System.Text.Json.JsonSerializerOptions.Default);

        Assert.NotNull(restored);
        Assert.Equal(mode, restored!.LinkFollowMode);
        Assert.Equal(mode.ToAria2Value(),
            TorrentOptionBuilder.Build(restored).Options["follow-torrent"]);
    }

    [Fact]
    public void FactoryDefault_FollowMode_IsMem()
        => Assert.Equal(TorrentLinkFollowMode.PayloadInMemory, new TorrentSettings().LinkFollowMode);

    [Fact]
    public void LinkFollowMode_Change_TriggersF2_NotF1()
    {
        var baseline = new TorrentSettings();
        var candidate = new TorrentSettings { LinkFollowMode = TorrentLinkFollowMode.TorrentFileOnly };

        var f2 = TorrentNewTorrentsScopeDetector.Detect(baseline, candidate);
        Assert.True(f2.HasNewTorrentsChanges);
        Assert.Contains(nameof(TorrentSettings.TorrentLinksAsPayload), f2.ChangedNewTorrentsKeys);

        var f1 = TorrentEngineRestartDetector.Detect(baseline, candidate);
        Assert.False(f1.RequiresEngineRestart);
        Assert.Empty(f1.ChangedRestartKeys);
    }

    // ---- Clause C: one-time unlimited-upload seeding hint ------------------

    [Fact]
    public void HintCopy_IsExactSpecString()
        => Assert.Equal(
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);

    [Theory]
    [InlineData(TorrentSeedGoalMode.UntilRatio, 0L, 0L, true)]
    [InlineData(TorrentSeedGoalMode.ForMinutes, 0L, 0L, true)]
    [InlineData(TorrentSeedGoalMode.NoSeed, 0L, 0L, false)]
    [InlineData(TorrentSeedGoalMode.UntilRatio, 1000L, 0L, false)]
    [InlineData(TorrentSeedGoalMode.UntilRatio, 0L, 1000L, false)]
    public void Hint_SurfacesOnlyWhenSeedingWithUnlimitedUpload(
        TorrentSeedGoalMode goal, long overall, long perTorrent, bool expected)
        => Assert.Equal(expected,
            TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(goal, overall, perTorrent));

    [Fact]
    public void Hint_OnceDismissed_SuppressedUntilReArm()
    {
        var state = new UnlimitedUploadSeedingHintState();
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadHintOnce(true, state.Dismissed));

        state.Dismiss();
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadHintOnce(true, state.Dismissed));

        state.ReArm();
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadHintOnce(true, state.Dismissed));
    }
}
