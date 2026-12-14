using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

public class ProgressFormatTests
{
    private static string ShellRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));

    private static string CoreRootDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Core"));

    private static DownloadRow MakeRow(long downloaded, long total, DownloadState state = DownloadState.Running)
    {
        var row = new DownloadRow { Url = "https://example.com/f.zip" };
        row.SetTerminated(state);
        if (downloaded > 0 || total > 0)
        {
            row.NoteProgress(downloaded, total);
        }
        return row;
    }

    [Fact]
    public void PercentText_UnknownTotal_IsEmpty()
    {
        var row = MakeRow(1024, 0, DownloadState.Running);
        Assert.Equal("", ProgressFormat.PercentText(row));
        Assert.True(ProgressFormat.IsUnknownSize(row));
    }

    [Fact]
    public void PercentText_RunningMidway_Rounds()
    {
        var row = MakeRow(424, 1000, DownloadState.Running);
        Assert.Equal("42%", ProgressFormat.PercentText(row));
    }

    [Fact]
    public void PercentText_RunningAtFullBytes_Caps99()
    {
        var row = MakeRow(10_000, 10_000, DownloadState.Running);
        Assert.Equal("99%", ProgressFormat.PercentText(row));
    }

    [Fact]
    public void PercentText_Completed_Is100()
    {
        var row = MakeRow(10_000, 10_000, DownloadState.Running);
        row.SetTerminated(DownloadState.Completed);
        Assert.Equal("100%", ProgressFormat.PercentText(row));
    }

    [Fact]
    public void PercentText_PausedAtFullBytes_Caps99()
    {
        var row = MakeRow(10_000, 10_000, DownloadState.Running);
        row.SetTerminated(DownloadState.Paused);
        Assert.Equal("99%", ProgressFormat.PercentText(row));
    }

    [Fact]
    public void BarPercent_RunningCap99_Completed100()
    {
        var unknown = MakeRow(500, 0, DownloadState.Running);
        Assert.Equal(0.0, ProgressFormat.BarPercent(unknown));

        var runningFull = MakeRow(10_000, 10_000, DownloadState.Running);
        Assert.Equal(99.0, ProgressFormat.BarPercent(runningFull));

        var pausedFull = MakeRow(10_000, 10_000, DownloadState.Paused);
        Assert.Equal(99.0, ProgressFormat.BarPercent(pausedFull));

        runningFull.SetTerminated(DownloadState.Completed);
        Assert.Equal(100.0, ProgressFormat.BarPercent(runningFull));

        var seeding = MakeRow(0, 0, DownloadState.Seeding);
        Assert.Equal(100.0, ProgressFormat.BarPercent(seeding));
    }

    [Fact]
    public void SizePair_DistinguishesNearEqualBytes()
    {
        var row = MakeRow(8_600_000, 8_640_000, DownloadState.Running);
        var text = ProgressFormat.SizePairText(row);
        Assert.NotNull(text);

        var parts = text.Split(" of ", StringSplitOptions.None);
        Assert.Equal(2, parts.Length);
        Assert.NotEqual(parts[0], parts[1]);
        Assert.Contains(ProgressFormat.FormatBytes(8_600_000), text, StringComparison.Ordinal);
        Assert.Contains(ProgressFormat.FormatBytes(8_640_000), text, StringComparison.Ordinal);
    }

    [Fact]
    public void SizePair_UnknownTotal_IsNull()
    {
        var row = MakeRow(5_000, 0, DownloadState.Running);
        Assert.Null(ProgressFormat.SizePairText(row));
    }

    [Fact]
    public void FormatBytes_Thresholds()
    {
        Assert.Equal("500 B", ProgressFormat.FormatBytes(500));
        Assert.Equal("2 KB", ProgressFormat.FormatBytes(1536));
        Assert.Equal("8.20 MB", ProgressFormat.FormatBytes(8_600_000));
        Assert.Equal("250.0 MB", ProgressFormat.FormatBytes(250L << 20));
        Assert.Equal("1.50 GB", ProgressFormat.FormatBytes((long)(1.5 * (1L << 30))));
        Assert.Equal("2 KB/s", ProgressFormat.FormatSpeed(2500));
    }

    [Fact]
    public void Mapper_AllStates()
    {
        Assert.Equal(ProgressDisplayState.Connecting,
            ProgressDisplayStateMapper.Map(MakeRow(0, 1000, DownloadState.Probing)));

        Assert.Equal(ProgressDisplayState.Downloading,
            ProgressDisplayStateMapper.Map(MakeRow(500, 1000, DownloadState.Running)));

        Assert.Equal(ProgressDisplayState.Paused,
            ProgressDisplayStateMapper.Map(MakeRow(500, 1000, DownloadState.Paused)));

        Assert.Equal(ProgressDisplayState.Completed,
            ProgressDisplayStateMapper.Map(MakeRow(1000, 1000, DownloadState.Completed)));

        Assert.Equal(ProgressDisplayState.Failed,
            ProgressDisplayStateMapper.Map(MakeRow(100, 1000, DownloadState.Error)));

        Assert.Equal(ProgressDisplayState.Cancelled,
            ProgressDisplayStateMapper.Map(MakeRow(100, 1000, DownloadState.Cancelled)));

        Assert.Equal(ProgressDisplayState.Queued,
            ProgressDisplayStateMapper.Map(MakeRow(0, 1000, DownloadState.Queued)));

        Assert.Equal(ProgressDisplayState.Seeding,
            ProgressDisplayStateMapper.Map(MakeRow(1000, 1000, DownloadState.Seeding)));

        Assert.Equal(ProgressDisplayState.Stalled,
            ProgressDisplayStateMapper.Map(MakeRow(500, 1000, DownloadState.Stalled)));

        var finalizingByBytes = MakeRow(1000, 1000, DownloadState.Running);
        Assert.Equal(ProgressDisplayState.Finalizing, ProgressDisplayStateMapper.Map(finalizingByBytes));

        var finalizingByMerging = MakeRow(500, 1000, DownloadState.Running);
        finalizingByMerging.NotePhase("Merging streams...");
        Assert.Equal(ProgressDisplayState.Finalizing, ProgressDisplayStateMapper.Map(finalizingByMerging));

        var finalizingByVerif = MakeRow(500, 1000, DownloadState.Running);
        finalizingByVerif.NotePhase("Verifying checksum...");
        Assert.Equal(ProgressDisplayState.Finalizing, ProgressDisplayStateMapper.Map(finalizingByVerif));

        var reconnecting = MakeRow(500, 1000, DownloadState.Running);
        reconnecting.NotePhase("Reconnecting (attempt 2)...");
        Assert.Equal(ProgressDisplayState.Reconnecting, ProgressDisplayStateMapper.Map(reconnecting));
    }

    [Fact]
    public void NullRow_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ProgressFormat.PercentText(null!));
        Assert.Throws<ArgumentNullException>(() => ProgressFormat.BarPercent(null!));
        Assert.Throws<ArgumentNullException>(() => ProgressFormat.IsUnknownSize(null!));
        Assert.Throws<ArgumentNullException>(() => ProgressFormat.SizePairText(null!));
        Assert.Throws<ArgumentNullException>(() => ProgressDisplayStateMapper.Map(null!));
    }

    [Fact]
    public void Source_LiveLimiterRegistry()
    {
        var source = File.ReadAllText(Path.Combine(ShellRootDir, "DownloadManager.cs"));
        Assert.Contains("_rowLimiterLists", source, StringComparison.Ordinal);
        Assert.Contains("SetRowSpeedLimit", source, StringComparison.Ordinal);
        Assert.Contains("SetLimit", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_ReconnectCallbacksWired()
    {
        var dash = File.ReadAllText(Path.Combine(CoreRootDir, "Engine", "DashDownloader.cs"));
        var hls = File.ReadAllText(Path.Combine(CoreRootDir, "Engine", "HlsDownloader.cs"));
        var manager = File.ReadAllText(Path.Combine(ShellRootDir, "DownloadManager.cs"));

        Assert.Contains("reconnectAttempt", dash, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reconnectAttempt", hls, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reconnectAttempt", manager, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EtaDecision_Cases()
    {
        Assert.Equal((true, 0.0), ProgressFormat.EtaDecision(0, 0, 0, 1000));
        Assert.Equal((true, 0.0), ProgressFormat.EtaDecision(2, 50_000, 50_000, 1_000_000));
        Assert.Equal((true, 0.0), ProgressFormat.EtaDecision(5, 0.5, 100_000, 1_000_000));

        var ok = ProgressFormat.EtaDecision(5, 90_000, 100_000, 5_000_000);
        Assert.False(ok.showCalculating);
        Assert.Equal(50.0, ok.etaSeconds, 3);

        Assert.Equal((true, 0.0), ProgressFormat.EtaDecision(5, 90_000, 1_000, 100_000_000_000));
        Assert.Equal((false, 0.0), ProgressFormat.EtaDecision(5, 90_000, 100_000, 0));
    }

    [Fact]
    public void NiceGraphScale_SpikeAtLeastPeak()
    {
        var spike = ProgressFormat.NiceGraphScaleBytes(1_700_000, 600_000);
        Assert.Equal(2L * 1024 * 1024, spike);
        Assert.True(spike >= 1_700_000);
        Assert.True(spike >= 600_000);

        Assert.Equal(1024L * 1024, ProgressFormat.NiceGraphScaleBytes(600_000, 600_000));
        Assert.Equal(1024L, ProgressFormat.NiceGraphScaleBytes(100, 100));
        Assert.Equal(1024L, ProgressFormat.NiceGraphScaleBytes(0, 0));
    }

    [Fact]
    public void RecentAverageSpeed_LastWindowOnly()
    {
        var samples = Enumerable.Range(1, 20).Select(x => (double)x).ToList();
        Assert.Equal(14.5, ProgressFormat.RecentAverageSpeed(samples, 12), 6);
        Assert.Equal(0.0, ProgressFormat.RecentAverageSpeed(Array.Empty<double>(), 12), 6);
    }

    [Fact]
    public void UnknownSize_RowSemantics()
    {
        var unknownHttp = MakeRow(0, 0, DownloadState.Running);
        unknownHttp.UnknownSize = true;
        unknownHttp.NoteProgress(2048, 2048);
        Assert.True(ProgressFormat.IsUnknownSize(unknownHttp));
        Assert.Equal(0L, unknownHttp.TotalSize);
        Assert.Equal(2048L, unknownHttp.Downloaded);
        Assert.Equal("", ProgressFormat.PercentText(unknownHttp));
        Assert.False(unknownHttp.CanResume);

        unknownHttp.SetTerminated(DownloadState.Completed);
        Assert.Equal("100%", ProgressFormat.PercentText(unknownHttp));

        var hlsUnknown = new DownloadRow { Url = "https://example.com/live.m3u8", StreamType = "hls" };
        hlsUnknown.NoteProgress(1024, 0);
        Assert.True(hlsUnknown.CanResume);

        var knownHttp = MakeRow(512, 4096, DownloadState.Running);
        Assert.False(ProgressFormat.IsUnknownSize(knownHttp));
        Assert.False(knownHttp.UnknownSize);
        Assert.True(knownHttp.CanResume);
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(28, "28 s")]
    [InlineData(59, "59 s")]
    [InlineData(60, "1 min 00 s")]
    [InlineData(185, "3 min 05 s")]
    [InlineData(3599, "59 min 59 s")]
    [InlineData(3600, "1 h 00 min")]
    [InlineData(3905, "1 h 05 min")]
    [InlineData(90061, "25 h 01 min")]
    public void FormatDurationShort_Cases(double seconds, string expected)
    {
        Assert.Equal(expected, ProgressFormat.FormatDurationShort(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void ReconnectSecondsLeft_Cases()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0, ProgressFormat.ReconnectSecondsLeft(null, now));
        Assert.Equal(0, ProgressFormat.ReconnectSecondsLeft(now.AddSeconds(-5), now));
        Assert.Equal(0, ProgressFormat.ReconnectSecondsLeft(now, now));
        Assert.Equal(9, ProgressFormat.ReconnectSecondsLeft(now.AddSeconds(8.2), now));
        Assert.Equal(8, ProgressFormat.ReconnectSecondsLeft(now.AddSeconds(8.0), now));
    }

    [Fact]
    public void GraphScaleDecision_OutlierClipped()
    {
        var samples = Enumerable.Repeat(102400.0, 59).Append(1_572_864.0).ToList();
        var (scaleBytes, spikeClipped, spikeValue) = ProgressFormat.GraphScaleDecision(samples);
        Assert.True(spikeClipped);
        Assert.Equal(102400L, scaleBytes);
        Assert.Equal(1_572_864.0, spikeValue);
    }

    [Fact]
    public void GraphScaleDecision_NoOutlier()
    {
        var samples = new double[] { 700000, 800000, 100000 };
        var (scaleBytes, spikeClipped, _) = ProgressFormat.GraphScaleDecision(samples);
        Assert.False(spikeClipped);
        Assert.Equal(1048576L, scaleBytes);
    }

    [Fact]
    public void PeakSpeed_EqualsSampleMax()
    {
        Assert.Equal(900000.0, ProgressFormat.PeakSpeed(new double[] { 100, 900000, 500 }));
        Assert.Equal(0.0, ProgressFormat.PeakSpeed(Array.Empty<double>()));
    }

    [Fact]
    public void NiceGraphScale_DecadeSeries()
    {
        Assert.Equal(1048576L, ProgressFormat.NiceGraphScaleBytes(600000, 600000));
        Assert.Equal(102400L, ProgressFormat.NiceGraphScaleBytes(102400, 102400));
        Assert.Equal(204800L, ProgressFormat.NiceGraphScaleBytes(102401, 0));
        Assert.Equal(2097152L, ProgressFormat.NiceGraphScaleBytes(1700000, 600000));
    }
}
