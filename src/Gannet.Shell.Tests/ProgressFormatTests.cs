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
}
