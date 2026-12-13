using System.Globalization;

namespace Gannet.Shell;

public enum ProgressDisplayState
{
    Connecting,
    Downloading,
    Paused,
    Reconnecting,
    Finalizing,
    Completed,
    Failed,
    Cancelled,
    Queued,
    Seeding,
    Stalled
}

internal static class ProgressFormat
{
    private const long OneKb = 1L << 10;
    private const long OneMb = 1L << 20;
    private const long HundredMb = 100L << 20;
    private const long OneGb = 1L << 30;

    public static string PercentText(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.State is DownloadState.Completed or DownloadState.Seeding)
        {
            return "100%";
        }

        var total = row.TotalSize;
        if (total <= 0)
        {
            return string.Empty;
        }

        var raw = 100.0 * Math.Max(0L, row.Downloaded) / total;
        var pct = (int)Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), 0, 99);
        return string.Create(CultureInfo.InvariantCulture, $"{pct}%");
    }

    public static double BarPercent(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.State is DownloadState.Completed or DownloadState.Seeding)
        {
            return 100.0;
        }

        var total = row.TotalSize;
        if (total <= 0)
        {
            return 0.0;
        }

        var raw = 100.0 * Math.Max(0L, row.Downloaded) / total;
        return Math.Clamp(raw, 0.0, 99.0);
    }

    public static bool IsUnknownSize(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.TotalSize <= 0;
    }

    public static string? SizePairText(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var total = row.TotalSize;
        if (total <= 0)
        {
            return null;
        }

        var downloaded = Math.Max(0L, row.Downloaded);
        return $"{FormatBytes(downloaded)} of {FormatBytes(total)}";
    }

    public static string FormatBytes(long bytes)
    {
        var clamped = Math.Max(0L, bytes);
        if (clamped < OneKb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{clamped} B");
        }

        if (clamped < OneMb)
        {
            var kb = Math.Max(1L, (long)Math.Round(clamped / (double)OneKb, MidpointRounding.AwayFromZero));
            return string.Create(CultureInfo.InvariantCulture, $"{kb} KB");
        }

        if (clamped < HundredMb)
        {
            var mb = clamped / (double)OneMb;
            return string.Create(CultureInfo.InvariantCulture, $"{mb:F2} MB");
        }

        if (clamped < OneGb)
        {
            var mb = clamped / (double)OneMb;
            return string.Create(CultureInfo.InvariantCulture, $"{mb:F1} MB");
        }

        var gb = clamped / (double)OneGb;
        return string.Create(CultureInfo.InvariantCulture, $"{gb:F2} GB");
    }

    public static string FormatSpeed(long bytesPerSecond)
        => FormatBytes(Math.Max(0L, bytesPerSecond)) + "/s";
}

internal static class ProgressDisplayStateMapper
{
    public static ProgressDisplayState Map(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.State switch
        {
            DownloadState.Completed => ProgressDisplayState.Completed,
            DownloadState.Cancelled => ProgressDisplayState.Cancelled,
            DownloadState.Error => ProgressDisplayState.Failed,
            DownloadState.Queued => ProgressDisplayState.Queued,
            DownloadState.Paused => ProgressDisplayState.Paused,
            DownloadState.Seeding => ProgressDisplayState.Seeding,
            DownloadState.Stalled => ProgressDisplayState.Stalled,
            DownloadState.Probing => ProgressDisplayState.Connecting,
            DownloadState.Running => MapRunning(row),
            _ => ProgressDisplayState.Connecting
        };
    }

    private static ProgressDisplayState MapRunning(DownloadRow row)
    {
        var phase = row.PhaseText;
        if (!string.IsNullOrEmpty(phase) &&
            phase.Contains("onnect", StringComparison.OrdinalIgnoreCase))
        {
            return ProgressDisplayState.Reconnecting;
        }

        var total = row.TotalSize;
        if ((total > 0 && row.Downloaded >= total) ||
            (!string.IsNullOrEmpty(phase) &&
             (phase.Contains("Merging", StringComparison.OrdinalIgnoreCase) ||
              phase.Contains("Verif", StringComparison.OrdinalIgnoreCase))))
        {
            return ProgressDisplayState.Finalizing;
        }

        return ProgressDisplayState.Downloading;
    }
}
