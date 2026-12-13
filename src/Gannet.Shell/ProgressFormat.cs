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

        if (row.UnknownSize || row.TotalSize <= 0)
        {
            return string.Empty;
        }

        var total = row.TotalSize;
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

        if (row.UnknownSize || row.TotalSize <= 0)
        {
            return 0.0;
        }

        var total = row.TotalSize;
        var raw = 100.0 * Math.Max(0L, row.Downloaded) / total;
        return Math.Clamp(raw, 0.0, 99.0);
    }

    public static bool IsUnknownSize(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.UnknownSize || row.TotalSize <= 0;
    }

    public static string? SizePairText(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.UnknownSize || row.TotalSize <= 0)
        {
            return null;
        }

        var total = row.TotalSize;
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

    internal static (bool showCalculating, double etaSeconds) EtaDecision(
        int sampleCount,
        double smoothedSpeed,
        double recentAverageSpeed,
        long remainingBytes)
    {
        if (sampleCount < 3) return (true, 0);
        if (!(recentAverageSpeed >= 1.0)) return (true, 0);
        if (smoothedSpeed < 0.01 * recentAverageSpeed) return (true, 0);
        if (remainingBytes <= 0) return (false, 0);

        var eta = remainingBytes / recentAverageSpeed;
        if (!(eta <= 86400.0)) return (true, 0);
        return (false, eta);
    }

    internal static long NiceGraphScaleBytes(double rawPeak, double smoothedPeak)
    {
        var needed = Math.Max(Math.Max(rawPeak, smoothedPeak), 1.0);
        for (var unit = 1024L; unit <= (1L << 40); unit *= 1024L)
        {
            foreach (var m in new[] { 1L, 2L, 5L })
            {
                if (needed <= (double)m * unit)
                {
                    return m * unit;
                }
            }
        }
        return 5L * (1L << 40);
    }

    internal static double RecentAverageSpeed(IReadOnlyList<double> samples, int window = 12)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0 || window <= 0) return 0.0;
        var take = Math.Min(window, samples.Count);
        var start = samples.Count - take;
        var sum = 0.0;
        for (var i = start; i < samples.Count; i++)
        {
            sum += samples[i];
        }
        return sum / take;
    }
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
