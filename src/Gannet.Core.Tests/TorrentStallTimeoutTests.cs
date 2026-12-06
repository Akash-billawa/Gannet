using System;
using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.53 (Feature F12 / B6, spec pages 9, 16, 19, 24, 26): pins the stall
// classifier truth table - the exact cases the spec mandates for turning a
// bt-stop-timeout stop into DownloadState.Stalled instead of Error, the
// seeding-phase shield, the hard-fault exclusions, and the persisted job
// snapshot that carries StallTimeoutSeconds.
public sealed class TorrentStallTimeoutTests
{
    [Fact]
    public void StallTimeoutSet_IncompleteTorrent_TimeoutAbort_IsStalled()
    {
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            isTorrent: true, configuredStallTimeoutSeconds: 5, isPayloadComplete: false,
            aria2Status: "error", aria2ErrorCode: "24", aria2ErrorMessage: "Download aborted."));
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", "28", "Timeout."));
        // This aria2 build (1.37.0) reports the bt-stop-timeout abort as EC_NO_URI.
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", "8", "No URI available."));
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 1800, false, "error", null, "Download aborted."));
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 1800, false, "stopped", null, "Timeout."));
        // Message-only timeout with no code at all.
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 60, false, "error", null, null, zeroSpeedElapsed: TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void StallTimeoutZero_Off_IsNotStalled()
    {
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 0, false, "error", "24", "Download aborted."));
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, -1, false, "error", "28", "Timeout."));
    }

    [Fact]
    public void PayloadComplete_SeedingPhase_IsNotStalled()
    {
        // The spec: once the download finished, the bt-stop-timeout check
        // ends, so it cannot cut seeding; such stops are never Stalled.
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, true, "error", "24", "Download aborted."));
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 60, true, "removed", "28", "Timeout."));
    }

    [Fact]
    public void NonTimeoutDiskOrFileErrors_AreNotStalled()
    {
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", "13", "disk error"));
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", "18", "file collision"));
        // Generic network errors are not stalls either.
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", "1", "http 400"));
        // A completely unknown code with no timeout message / elapsed time.
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", null, null));
    }

    [Fact]
    public void NonTorrentJob_IsNeverStalled()
    {
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            false, 5, false, "error", "24", "Download aborted."));
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            false, 5, false, "error", null, null, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void ZeroSpeedElapsed_AtConfiguredWindow_IsStalled_BeforeWindow_IsNot()
    {
        Assert.True(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", null, null, TimeSpan.FromSeconds(5)));
        Assert.False(TorrentStallClassifier.IsStallTimeoutStop(
            true, 5, false, "error", null, null, TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public void StalledStatusText_AndDiagnostic_AreSpecExact()
    {
        Assert.Equal("Stalled", TorrentStallClassifier.StalledStatusText);

        var diagnostic = TorrentStallClassifier.FormatStalledDiagnostic(5);
        Assert.Contains("Stalled", diagnostic);
        Assert.Contains("5 s", diagnostic);
        Assert.Contains("Retry", diagnostic);

        Assert.Equal("1 h 30 min", TorrentStallClassifier.FormatDuration(5400));
        Assert.Equal("5 s", TorrentStallClassifier.FormatDuration(5));
        Assert.Equal("30 min", TorrentStallClassifier.FormatDuration(1800));
    }

    [Fact]
    public void JobSnapshot_Carries_StallTimeoutSeconds_RoundTrip()
    {
        var settings = new TorrentSettings { StallTimeoutSeconds = 5 };
        var snapshot = TorrentJobOptionsSnapshot.From(settings);
        Assert.Equal(5, snapshot.StallTimeoutSeconds);

        var json = JsonSerializer.Serialize(snapshot);
        var restored = JsonSerializer.Deserialize<TorrentJobOptionsSnapshot>(json);
        Assert.NotNull(restored);
        Assert.Equal(5, restored!.StallTimeoutSeconds);
    }
}
