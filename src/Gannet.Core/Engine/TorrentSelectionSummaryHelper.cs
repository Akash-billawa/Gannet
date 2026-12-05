using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Engine;

/// <summary>
/// Formats user-facing resolution and selection summaries for BitTorrent / magnet payloads.
/// Prevents confusing copy like "largest selected" on single-file torrents.
/// </summary>
public static class TorrentSelectionSummaryHelper
{
    public static string FormatResolutionDetail(
        int totalFilesCount,
        long totalBytes,
        int selectedCount,
        long selectedBytes,
        long largestFileLength,
        bool isLargestSelected)
    {
        if (totalFilesCount <= 0) return string.Empty;

        var totalSizeStr = FormatBytes(totalBytes);

        // Single-file torrent: "largest selected" is invalid and misleading because there is only one file.
        if (totalFilesCount == 1)
        {
            return selectedCount == 1
                ? $"1 file · {totalSizeStr}"
                : $"1 file · {totalSizeStr} · no files selected";
        }

        // Multi-file torrent: accurately report selection state
        if (selectedCount == totalFilesCount)
        {
            return $"{totalFilesCount:N0} files · {totalSizeStr} · all selected";
        }

        if (selectedCount == 0)
        {
            return $"{totalFilesCount:N0} files · {totalSizeStr} · no files selected";
        }

        if (selectedCount == 1 && isLargestSelected)
        {
            return $"{totalFilesCount:N0} files · {totalSizeStr} · largest selected ({FormatBytes(largestFileLength)})";
        }

        return $"{totalFilesCount:N0} files · {totalSizeStr} · {selectedCount:N0} selected ({FormatBytes(selectedBytes)})";
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):F2} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):F1} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):F1} KB",
        _ => $"{bytes} B"
    };
}
