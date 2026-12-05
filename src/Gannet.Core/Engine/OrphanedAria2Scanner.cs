using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Gannet.Core.Engine;

// TASK 0.55 (Feature F14 / B8, spec - "Orphaned .aria2 Cleanup Tool &
// 3-Choice Row Delete"): finds aria2 control (.aria2) files that belong to no
// known download row, so the operator can delete them without touching any row
// or any payload.
//
// A *.aria2 file is NOT an orphan when its base payload path matches any
// active row (case-insensitive), nor when it is the control marker of a
// multi-file torrent root (the <root>.aria2 sits next to the folder named by
// the row's persisted TorrentRootFolder). Files under the internal
// metadata-cache / internal cache tree are never reported (the app prunes its
// own cache).
// Safety guard: only files whose path ends with .aria2 (case-insensitive) are
// ever returned, so an adjacent payload can never be deleted by this tool.
public sealed class OrphanedControlFileEntry
{
    public string Path { get; }
    public long SizeBytes { get; }

    public OrphanedControlFileEntry(string path, long sizeBytes)
    {
        Path = path;
        SizeBytes = sizeBytes;
    }
}

public sealed class OrphanedAria2ScanResult
{
    public IReadOnlyList<OrphanedControlFileEntry> Orphans { get; init; } = Array.Empty<OrphanedControlFileEntry>();
    public int FilesScanned { get; init; }
    public int ActiveControlFiles { get; init; }
    public IReadOnlyList<string> SkippedDirectories { get; init; } = Array.Empty<string>();
}

public static class OrphanedAria2Scanner
{
    public const string Aria2Suffix = ".aria2";

    /// <summary>Structural guard: only .aria2 paths may ever be treated as orphans.</summary>
    public static bool IsAria2Path(string? path)
        => !string.IsNullOrEmpty(path)
           && path.EndsWith(Aria2Suffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Scan candidate directories (recursively) for *.aria2 control files
    /// that match no known download row.
    /// <paramref name="candidateDirectories"/> - e.g. the profile downloads
    /// folder, the TorrentFileFolder, and the distinct destination dirs of
    /// rows in the DownloadStore.
    /// <paramref name="activeTargetPaths"/> - every active row's TargetPath.
    /// <paramref name="activeRootDirectories"/> - the effective root folders
    /// of multi-file torrent rows (Path.Combine(jobDir, TorrentRootFolder)).
    /// <paramref name="internalExcludeRoots"/> - internal app trees (e.g. the
    /// metadata cache) that must never be reported as orphans.
    /// </summary>
    public static OrphanedAria2ScanResult Scan(
        IEnumerable<string> candidateDirectories,
        IEnumerable<string> activeTargetPaths,
        IEnumerable<string> activeRootDirectories,
        IEnumerable<string>? internalExcludeRoots = null)
    {
        var activePaths = NormalizeFullSet(activeTargetPaths);
        var activeRoots = NormalizeFullList(activeRootDirectories);
        var excludeRoots = NormalizeFullList(internalExcludeRoots);

        var orphans = new List<OrphanedControlFileEntry>();
        var skipped = new List<string>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scanned = 0;
        var active = 0;

        foreach (var dir in candidateDirectories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string normalizedDir;
            try { normalizedDir = NormalizeFullPath(dir); }
            catch { skipped.Add(dir); continue; }
            if (IsUnderAnyRoot(normalizedDir, excludeRoots)) continue;
            if (!Directory.Exists(normalizedDir)) continue;

            // Manual traversal so one unreadable subdirectory never aborts the scan.
            var pending = new Stack<string>();
            pending.Push(normalizedDir);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                string[] files;
                string[] subDirs;
                try
                {
                    files = Directory.GetFiles(current, "*" + Aria2Suffix);
                    subDirs = Directory.GetDirectories(current);
                }
                catch (Exception)
                {
                    skipped.Add(current);
                    continue;
                }

                foreach (var sub in subDirs)
                {
                    try { if (IsUnderAnyRoot(NormalizeFullPath(sub), excludeRoots)) continue; }
                    catch { continue; }
                    pending.Push(sub);
                }

                foreach (var file in files)
                {
                    string full;
                    try { full = NormalizeFullPath(file); }
                    catch { continue; }
                    scanned++;

                    // Safety guard (spec): refuse any path not ending .aria2.
                    if (!IsAria2Path(full)) continue;
                    if (IsUnderAnyRoot(full, excludeRoots)) continue;
                    if (!seenPaths.Add(full)) continue;

                    var basePath = full.Substring(0, full.Length - Aria2Suffix.Length);
                    if (IsActiveBase(basePath, activePaths, activeRoots))
                    {
                        active++;
                        continue;
                    }

                    long size = 0;
                    try { size = new FileInfo(full).Length; } catch { /* size is advisory */ }
                    orphans.Add(new OrphanedControlFileEntry(full, size));
                }
            }
        }

        orphans.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return new OrphanedAria2ScanResult
        {
            Orphans = orphans,
            FilesScanned = scanned,
            ActiveControlFiles = active,
            SkippedDirectories = skipped
        };
    }

    /// <summary>
    /// A base payload path is active when it matches a row's TargetPath exactly,
    /// equals a multi-file torrent's effective root folder (the &lt;root&gt;.aria2
    /// marker next to it), or is nested inside such a root folder.
    /// </summary>
    private static bool IsActiveBase(string basePath, HashSet<string> activePaths, List<string> activeRoots)
    {
        if (activePaths.Contains(basePath)) return true;
        foreach (var root in activeRoots)
        {
            if (string.Equals(basePath, root, StringComparison.OrdinalIgnoreCase)) return true;
            if (basePath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static HashSet<string> NormalizeFullSet(IEnumerable<string>? paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths is null) return set;
        foreach (var p in paths)
        {
            try
            {
                var full = NormalizeFullPath(p);
                if (!string.IsNullOrEmpty(full)) set.Add(full);
            }
            catch { /* unreadable path: treated as absent */ }
        }
        return set;
    }

    private static List<string> NormalizeFullList(IEnumerable<string>? paths)
    {
        var list = new List<string>();
        if (paths is null) return list;
        foreach (var p in paths)
        {
            try
            {
                var full = NormalizeFullPath(p);
                if (!string.IsNullOrEmpty(full)) list.Add(full);
            }
            catch { /* unreadable path: treated as absent */ }
        }
        return list;
    }

    private static string NormalizeFullPath(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsUnderAnyRoot(string fullPath, IEnumerable<string> excludeRoots)
    {
        foreach (var root in excludeRoots)
        {
            if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
