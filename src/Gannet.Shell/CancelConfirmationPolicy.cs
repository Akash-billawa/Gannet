using Gannet.Core.Engine;

namespace Gannet.Shell;

internal static class CancelConfirmationPolicy
{
    internal const long ThresholdBytes = 10L * 1024 * 1024;

    public static bool IsTorrent(DownloadRow row)
    {
        if (string.Equals(row.StreamType, "torrent", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(row.TorrentInfoHash)) return true;
        if (string.Equals(row.Category, "Torrents", StringComparison.OrdinalIgnoreCase)) return true;
        if (row.FileNameText.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)) return true;
        return row.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
            || MagnetLink.IsMagnet(row.Url);
    }

    public static bool RequiresInlineConfirmation(AppSettings? settings, DownloadRow row)
    {
        if (settings is not null && !settings.ConfirmBeforeCancelling) return false;
        if (IsTorrent(row)) return true;
        return row.Downloaded >= ThresholdBytes;
    }
}
