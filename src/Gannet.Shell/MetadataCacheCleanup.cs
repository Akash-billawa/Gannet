using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Shell;

// TASK 0.44 (Feature F3 / A3, QQ-13 safety rule): deterministic pruning of
// stale magnet-metadata cache entries, invoked at app startup and whenever
// the Torrents storage settings are saved. Only files named
// <40-hex-infohash>.torrent (and .aria2 sidecars) inside the resolved
// metadata cache directory are candidates; entries whose infohash is still
// referenced by any known row are never deleted; entries newer than
// MetadataUnusedDays days are preserved. The audit line documents the sweep.
// Never throws.
internal static class MetadataCacheCleanup
{
    internal static void Run(Gannet.Core.Engine.TorrentSettings torrents, IReadOnlyList<DownloadRow> rows)
    {
        ArgumentNullException.ThrowIfNull(torrents);
        try
        {
            var dir = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(
                torrents, Gannet.Core.Engine.ProfileRoot.Root);
            // QQ-13: treat every known torrent row (any state, any lane,
            // completed-but-seeding included) as an active reference; a row
            // the user can still see must never lose its metadata cache entry.
            var active = new HashSet<string>(
                rows.Select(r => r.TorrentInfoHash)
                    .Where(h => !string.IsNullOrWhiteSpace(h)),
                StringComparer.OrdinalIgnoreCase);
            var days = Math.Max(0, torrents.MetadataUnusedDays);
            // TASK 0.70: single spec-shaped pass (Max of last-write/access,
            // active-infohash guard, 90 days) drives both audit lines.
            var specResult = Gannet.Core.Engine.MetadataCacheCleaner.PruneUnusedEntries(
                dir, active, DateTime.UtcNow, days);
            DownloadStore.Audit(
                $"metadata-cache-cleanup: dir={dir} removed={specResult.EvictedCount} keptActive={active.Count} thresholdDays={days}");
            if (specResult.EvictedCount > 0)
                DownloadStore.Audit($"metadata-cache-evicted: count={specResult.EvictedCount} maxAgeDays={days}");
        }
        catch (Exception ex)
        {
            // Cleanup is hygiene, never a gate: log and move on.
            try { DownloadStore.Audit($"metadata-cache-cleanup: skipped ({ex.Message})"); } catch { }
        }
    }
}
