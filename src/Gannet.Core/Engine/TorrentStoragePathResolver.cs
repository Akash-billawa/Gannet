using System;
using System.Collections.Generic;
using System.IO;

namespace Gannet.Core.Engine;

// TASK 0.44 (Feature F3 / A3, AT-11 storage scope): deterministic resolution
// of the four persisted storage knobs. Nothing here reads process state,
// environment variables, or settings files; every input is explicit so the
// rules are unit-pinned one by one.
public static class TorrentStoragePathResolver
{
    // ---- DhtRoutingTableFile (spec: engine-restart scope) -------------------

    // Given the configured value and the profile root, resolves the two DHT
    // routing-table files to pass as --dht-file-path / --dht-file-path6.
    //
    //   configuredDhtPath blank            -> <profileRoot>\dht.dat / <profileRoot>\dht6.dat
    //   configuredDhtPath directory        -> <dir>\dht.dat / <dir>\dht6.dat
    //   configuredDhtPath ends with \ or /  -> <dir>\dht.dat / <dir>\dht6.dat
    //   configuredDhtPath is a file path   -> path / same path with "6" inserted before the extension
    //   (my-dht.dat -> my-dht6.dat; no extension -> my-dht appends "6": my-dht6)
    //
    // The parent directory is created when missing (best effort; a failure to
    // create defers to the caller which still emits the flags so aria2 fails
    // loudly rather than silently using $HOME).
    public static (string Path1, string Path6) ResolveDhtFilePaths(string? configuredDhtPath, string profileRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileRoot);
        var configured = configuredDhtPath?.Trim();
        if (string.IsNullOrWhiteSpace(configured))
        {
            return (Path.Combine(profileRoot, "dht.dat"), Path.Combine(profileRoot, "dht6.dat"));
        }

        var endsWithSlash = configured.EndsWith("\\", StringComparison.Ordinal)
            || configured.EndsWith("/", StringComparison.Ordinal);
        var isExistingDirectory = false;
        try { isExistingDirectory = Directory.Exists(configured.TrimEnd('\\', '/')); } catch { }
        if (endsWithSlash || isExistingDirectory)
        {
            var dir = configured.TrimEnd('\\', '/');
            return (Path.Combine(dir, "dht.dat"), Path.Combine(dir, "dht6.dat"));
        }

        // Treat as a file path. Insert "6" before the LAST extension; a file
        // without an extension simply has "6" appended ("my-dht" -> "my-dht6").
        var path6 = Insert6BeforeExtension(configured);
        EnsureParentDirectory(configured);
        EnsureParentDirectory(path6);
        return (Path.Combine(configured), Path.Combine(path6));
    }

    private static string Insert6BeforeExtension(string file)
    {
        var combined = Path.GetFileName(file);
        var dir = Path.GetDirectoryName(file);
        var ext = Path.GetExtension(combined); // includes leading '.', or ""
        var stem = combined.Substring(0, combined.Length - ext.Length);
        var with6 = stem + "6" + ext;
        return string.IsNullOrEmpty(dir) ? with6 : Path.Combine(dir, with6);
    }

    private static void EnsureParentDirectory(string file)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch { /* best effort; the spawned engine surfaces any real failure */ }
    }

    // ---- MetadataCacheFolder (spec: Gannet scope, immediate) ----------------

    // Central resolution for the directory holding <infohash>.torrent cache
    // entries. settings.MetadataCacheFolder wins when non-blank and a safe
    // absolute path; otherwise the profile default <profileRoot>\metadata-cache.
    // Unsafe/unusable configured paths fall back to the default (an honest
    // cache location beats an exception at probe time).
    public static string ResolveMetadataCacheDirectory(TorrentSettings? settings, string profileRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileRoot);
        var configured = settings?.MetadataCacheFolder?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && TrySafeAbsoluteDirectory(configured, out var safe))
        {
            return safe;
        }
        return Path.Combine(profileRoot, "metadata-cache");
    }

    // ---- TorrentFileFolder (spec: Gannet scope, immediate) ------------------

    // Resolves the default destination for saving .torrent metadata files.
    // settings.TorrentFileFolder wins when non-blank and safe; otherwise
    // <defaultDownloadDir>\Torrents (the spec default).
    public static string ResolveTorrentFileDirectory(TorrentSettings? settings, string defaultDownloadDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultDownloadDir);
        var configured = settings?.TorrentFileFolder?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && TrySafeAbsoluteDirectory(configured, out var safe))
        {
            return safe;
        }
        return Path.Combine(defaultDownloadDir, "Torrents");
    }

    // A "safe absolute directory" is rooted, contains no wildcard characters,
    // and canonicalizes cleanly. The directory is created on demand.
    private static bool TrySafeAbsoluteDirectory(string configured, out string fullPath)
    {
        fullPath = string.Empty;
        try
        {
            if (configured.IndexOfAny(new[] { '*', '?', '<', '>', '|', '"' }) >= 0) return false;
            if (!Path.IsPathRooted(configured)) return false;
            var full = Path.GetFullPath(configured);
            Directory.CreateDirectory(full);
            fullPath = full;
            return true;
        }
        catch
        {
            return false;
        }
    }
}

// TASK 0.44 (Feature F3 / A3): deterministic pruning of stale magnet-metadata
// cache entries. Safety contract (QQ-13):
//   - only files named exactly <40 hex>.torrent or <40 hex>.torrent.aria2 in cacheDir are candidates;
//   - files whose infohash appears in activeInfohashes (case-insensitive) are NEVER deleted;
//   - files newer than unusedDays days are preserved;
//   - unusedDays <= 0 disables deletion entirely (0 retention = "keep everything", never "wipe everything");
//   - deletes are best-effort per file; a failure is counted, not thrown;
//   - only cache entries are touched - never user payloads, journals, or rows.
public static class MetadataCacheCleaner
{
    public sealed record Result(int RemovedCount, int KeptActiveCount, int KeptRecentCount);

    // TASK 0.70: spec-shaped result for the 90-day eviction pass.
    public sealed record MetadataCacheCleanupResult(
        int ScannedCount, int EvictedCount, IReadOnlyList<string> EvictedFiles);

    public static MetadataCacheCleanupResult PruneUnusedEntries(
        string cacheDirectory, IReadOnlySet<string> activeInfoHashes, DateTime utcNow,
        int maxUnusedDays = 90)
    {
        var evicted = new List<string>();
        int scanned = 0;
        if (string.IsNullOrWhiteSpace(cacheDirectory) || maxUnusedDays <= 0 || !Directory.Exists(cacheDirectory))
            return new MetadataCacheCleanupResult(0, 0, evicted);
        var cutoff = utcNow.AddDays(-maxUnusedDays);
        foreach (var file in Directory.GetFiles(cacheDirectory, "*.torrent"))
        {
            scanned++;
            var infohash = CandidateInfoHash(Path.GetFileName(file));
            if (infohash is null) continue;
            if (activeInfoHashes is not null && ActiveContains(activeInfoHashes, infohash)) continue;
            try
            {
                var fi = new FileInfo(file);
                var lastUsed = fi.LastWriteTimeUtc > fi.LastAccessTimeUtc
                    ? fi.LastWriteTimeUtc : fi.LastAccessTimeUtc;
                if (lastUsed >= cutoff) continue;
                File.Delete(file);
                evicted.Add(Path.GetFileName(file));
            }
            catch { /* hygiene never throws */ }
        }
        return new MetadataCacheCleanupResult(scanned, evicted.Count, evicted);
    }

    // TASK 0.70: a cache hit/save refreshes the entry so active metadata is
    // never aged out (LastWriteTimeUtc is the spec's "touch" signal).
    public static void TouchCacheEntry(string cacheFilePath, DateTime utcNow)
    {
        try
        {
            if (File.Exists(cacheFilePath)) File.SetLastWriteTimeUtc(cacheFilePath, utcNow);
        }
        catch { }
    }

    public static Result PruneUnusedEntries(string cacheDir, int unusedDays, IReadOnlySet<string> activeInfohashes, DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDir);
        var removed = 0;
        var keptActive = 0;
        var keptRecent = 0;

        if (unusedDays <= 0)
        {
            return new Result(0, 0, 0);
        }

        string[] files;
        try
        {
            if (!Directory.Exists(cacheDir)) return new Result(0, 0, 0);
            files = Directory.GetFiles(cacheDir);
        }
        catch
        {
            return new Result(0, 0, 0);
        }

        var cutoff = utcNow.AddDays(-unusedDays);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var infohash = CandidateInfoHash(name);
            if (infohash is null) continue; // not a metadata cache entry: untouched

            if (activeInfohashes is not null && ActiveContains(activeInfohashes, infohash))
            {
                keptActive++;
                continue;
            }

            FileInfo fi;
            try { fi = new FileInfo(file); }
            catch { continue; }
            if (fi.LastWriteTimeUtc >= cutoff)
            {
                keptRecent++;
                continue;
            }

            try
            {
                File.Delete(file);
                removed++;
            }
            catch
            {
                // permissions/locks: skip, never crash a sweep over a cleanup.
            }
        }

        return new Result(removed, keptActive, keptRecent);
    }

    // Unambiguous case-insensitive match, independent of the caller's set
    // comparer (spec: "Skips any file whose infohash is in activeInfohashes
    // (case-insensitive)"). Active-row counts are tiny; the O(n) probe is
    // deliberate so the contract holds for ANY constructed set.
    private static bool ActiveContains(IReadOnlySet<string> set, string infohash)
    {
        foreach (var entry in set)
        {
            if (string.Equals(entry, infohash, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // "<40-hex>.torrent" and "<40-hex>.torrent.aria2" are the only recognized
    // metadata cache entries; everything else in the folder is user data.
    private static string? CandidateInfoHash(string fileName)
    {
        const string suffix = ".torrent";
        const string aria2Suffix = ".torrent.aria2";
        string candidate;
        if (fileName.EndsWith(aria2Suffix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = fileName.Substring(0, fileName.Length - aria2Suffix.Length);
        }
        else if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = fileName.Substring(0, fileName.Length - suffix.Length);
        }
        else
        {
            return null;
        }
        if (candidate.Length != 40) return null;
        foreach (var ch in candidate)
        {
            var ok = (ch >= '0' && ch <= '9')
                || (ch >= 'a' && ch <= 'f')
                || (ch >= 'A' && ch <= 'F');
            if (!ok) return null;
        }
        return candidate;
    }
}
