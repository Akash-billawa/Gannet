using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.47 (Feature F6 / A6, spec page 4 — "Five explicit warning triggers"):
// pins the exact Page-4 warning strings byte-for-byte and the three
// predicates that decide visibility. Anybody editing the spec table, the
// Core helper, or the Settings dialog in one place will fail this build.
public sealed class TorrentWarningCopyHelperTests
{
    [Fact]
    public void DhtOffWarning_MatchesPage4ByteForByte()
    {
        Assert.Equal(
            "Turning off DHT also turns off UDP trackers, which many public torrents rely on. Magnets may stop finding peers.",
            TorrentWarningCopyHelper.DhtOffWarning);
    }

    [Fact]
    public void RequireEncryptedPayloadWarning_MatchesPage4ByteForByte()
    {
        Assert.Equal(
            "Peers without encryption support are skipped. Expect fewer peers and slower starts.",
            TorrentWarningCopyHelper.RequireEncryptedPayloadWarning);
    }

    [Fact]
    public void UnlimitedUploadWhileSeedingWarning_MatchesPage4ByteForByte()
    {
        Assert.Equal(
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
    }

    [Fact]
    public void EngineRestartWarning_MatchesPage4ByteForByte()
    {
        Assert.Equal(
            "Applying this restarts the torrent engine. Active torrents pause for a few seconds, then resume.",
            TorrentWarningCopyHelper.EngineRestartWarning);
    }

    [Fact]
    public void FormatDeleteUnselectedFilesWarning_SingularAndPluralMatchPage4()
    {
        Assert.Equal(
            "When this torrent finishes, Gannet will delete 1 file (1.2 KB) that you did not select.",
            TorrentWarningCopyHelper.FormatDeleteUnselectedFilesWarning(1, "1.2 KB"));
        Assert.Equal(
            "When this torrent finishes, Gannet will delete 3 files (4.5 MB) that you did not select.",
            TorrentWarningCopyHelper.FormatDeleteUnselectedFilesWarning(3, "4.5 MB"));
    }

    [Fact]
    public void DhtOff_Predicate_HiddenWhenOn_ShownWhenOff()
    {
        Assert.False(TorrentWarningCopyHelper.ShouldShowDhtOffWarning(true));
        Assert.True(TorrentWarningCopyHelper.ShouldShowDhtOffWarning(false));
    }

    [Fact]
    public void RequireEncryptedPayload_PredicateAcrossAllThreeModes()
    {
        Assert.False(TorrentWarningCopyHelper.ShouldShowRequireEncryptedPayloadWarning(TorrentEncryptionMode.LegacyAllowed));
        Assert.False(TorrentWarningCopyHelper.ShouldShowRequireEncryptedPayloadWarning(TorrentEncryptionMode.RequireObfuscation));
        Assert.True(TorrentWarningCopyHelper.ShouldShowRequireEncryptedPayloadWarning(TorrentEncryptionMode.RequireEncryptedPayload));
    }

    [Fact]
    public void UnlimitedUploadWhileSeeding_PredicateMatrix()
    {
        // NoSeed + 0 caps => hidden (no unlimited seeding is happening).
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.NoSeed, 0, 0));

        // Every non-NoSeed goal + both caps 0 => visible.
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.UntilRatio, 0, 0));
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.ForMinutes, 0, 0));
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.RatioOrMinutes, 0, 0));
        Assert.True(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.UntilStopped, 0, 0));

        // Any positive global cap => hidden (uploads are no longer unlimited).
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.UntilRatio, 1024 * 256, 0));

        // Any positive per-torrent cap => hidden, even if global is 0.
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.UntilRatio, 0, 1024 * 64));

        // Positive caps on both + non-NoSeed => hidden.
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.UntilStopped, 1024 * 256, 1024 * 64));

        // NoSeed with caps set => hidden (belt and braces).
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.NoSeed, 1024 * 256, 1024 * 64));

        // Reset-to-default flow: user switches to NoSeed => banner goes away
        // even with 0/0 caps (restore-defaults contract).
        Assert.False(TorrentWarningCopyHelper.ShouldShowUnlimitedUploadWhileSeedingWarning(
            TorrentSeedGoalMode.NoSeed, 0, 0));
    }
}
