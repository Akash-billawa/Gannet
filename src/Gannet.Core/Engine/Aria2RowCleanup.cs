using System;
using System.IO;

namespace Gannet.Core.Engine;

// TASK 0.55 (Feature F14 / B8): deterministic audit lines for the orphan
// cleanup tool and the 3-choice row delete. Both are asserted verbatim by the
// task unit tests (Page: audit lines must be machine-checkable).
public static class RowDeleteAudit
{
    public static string OrphanAria2Cleanup(int deleted)
        => $"orphan-aria2-cleanup: deleted={deleted}";

    public static string RowDelete(string? cycleId, RowDeleteCleanupMode mode, bool payloadDeleted, bool controlDeleted)
        => $"row-delete: id={cycleId} mode={mode} payloadDeleted={B(payloadDeleted)} controlDeleted={B(controlDeleted)}";

    private static string B(bool value) => value ? "true" : "false";
}

/// <summary>What was deleted while removing a row ("neither" keeps everything).</summary>
public sealed class RowDeleteCleanupResult
{
    public bool PayloadDeleted { get; init; }
    public bool ControlDeleted { get; init; }
}

/// <summary>
/// TASK 0.55 (Feature F14 / B8): the file-deletion mechanics behind the
/// 3-choice row delete. Every entry point is total (never throws) and only
/// ever touches the exact artefacts named by the mode.
/// </summary>
public static class Aria2RowCleanup
{
    /// <summary>
    /// Payload and control file. Deletes the payload file, the torrent root
    /// folder for a multi-file job (guarded: single path segment, inside the
    /// job's directory), the artefacts the row wrote while running (.ytdl,
    /// .part*), and then the control file(s).
    /// </summary>
    public static RowDeleteCleanupResult PayloadAndControl(string? targetPath, string? torrentRootFolder = null)
    {
        var payloadDeleted = false;

        if (!string.IsNullOrWhiteSpace(targetPath))
        {
            payloadDeleted |= TryDeleteFile(targetPath);
            TryDeleteFile(targetPath + ".ytdl");
            DeletePartArtifacts(targetPath);
            payloadDeleted |= TryDeleteTorrentPayloadRoot(targetPath, torrentRootFolder);
        }

        var controlDeleted = DeleteControlFiles(targetPath, torrentRootFolder) > 0;
        return new RowDeleteCleanupResult { PayloadDeleted = payloadDeleted, ControlDeleted = controlDeleted };
    }

    /// <summary>
    /// Control file only. Deletes the aria2 control markers of the row
    /// (<target>.aria2 and, for multi-file jobs, &lt;root&gt;.aria2 next to the
    /// root folder) and leaves the payload - and every side artefact - untouched.
    /// </summary>
    public static RowDeleteCleanupResult ControlOnly(string? targetPath, string? torrentRootFolder = null)
        => new() { PayloadDeleted = false, ControlDeleted = DeleteControlFiles(targetPath, torrentRootFolder) > 0 };

    /// <summary>Neither. Keeps every file on disk; removes only the row.</summary>
    public static RowDeleteCleanupResult Neither(string? targetPath, string? torrentRootFolder = null)
        => new() { PayloadDeleted = false, ControlDeleted = false };

    /// <summary>
    /// Delete the aria2 control markers for a row. Single-file jobs:
    /// &lt;target&gt;.aria2 next to the payload. Multi-file jobs additionally
    /// (or instead): &lt;root&gt;.aria2 next to the root folder, guarded to a
    /// single path segment so a malformed persisted root can never escape
    /// the job directory. Returns the number of control files deleted.
    /// </summary>
    public static int DeleteControlFiles(string? targetPath, string? torrentRootFolder = null)
    {
        var deleted = 0;
        if (!string.IsNullOrWhiteSpace(targetPath))
        {
            if (TryDeleteFile(targetPath + ".aria2")) deleted++;
            var dir = Path.GetDirectoryName(targetPath);
            var root = (torrentRootFolder ?? string.Empty).Trim();
            if (dir is { Length: > 0 } && IsSafeRootSegment(root))
            {
                var marker = Path.Combine(dir, root + ".aria2");
                // A different escape guard on the joined path: still one segment.
                if (IsDirectChild(marker, dir) && TryDeleteFile(marker)) deleted++;
            }
        }
        return deleted;
    }

    /// <summary>Delete .part* side artefacts next to the target (yt-dlp/HLS). Returns count.</summary>
    public static int DeletePartArtifacts(string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath);
        var name = Path.GetFileName(targetPath);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name) || !Directory.Exists(directory)) return 0;
        var deleted = 0;
        try
        {
            foreach (var part in Directory.EnumerateFiles(directory, name + ".part*"))
            {
                if (TryDeleteFile(part)) deleted++;
            }
        }
        catch { /* best effort */ }
        return deleted;
    }

    /// <summary>
    /// Delete a multi-file torrent's payload root folder recursively. Guarded:
    /// the persisted root must be a single path segment (no rooted path, no
    /// separators, no traversal), the job directory must exist, and the root
    /// must be a direct child of the job directory.
    /// </summary>
    public static bool TryDeleteTorrentPayloadRoot(string? targetPath, string? torrentRootFolder)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return false;
        var root = (torrentRootFolder ?? string.Empty).Trim();
        if (!IsSafeRootSegment(root)) return false;

        var jobDir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrWhiteSpace(jobDir)) return false;
        string fullJobDir;
        string effective;
        try
        {
            fullJobDir = Path.GetFullPath(jobDir).TrimEnd(Path.DirectorySeparatorChar);
            effective = Path.GetFullPath(Path.Combine(fullJobDir, root));
        }
        catch { return false; }

        if (!effective.StartsWith(fullJobDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        try { if (Directory.Exists(effective)) { Directory.Delete(effective, recursive: true); return true; } return false; }
        catch { return false; }
    }

    /// <summary>True when path exists and is a file that was deleted.</summary>
    public static bool TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); return true; } return false; }
        catch { return false; }
    }

    private static bool IsSafeRootSegment(string root)
        => root.Length > 0
           && !Path.IsPathRooted(root)
           && root.IndexOf('/') < 0
           && root.IndexOf('\\') < 0
           && root != "." && root != "..";

    private static bool IsDirectChild(string candidate, string parent)
    {
        try
        {
            var fullCandidate = Path.GetFullPath(candidate);
            var fullParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(fullCandidate);
            return string.Equals(Path.GetDirectoryName(fullCandidate), fullParent, StringComparison.OrdinalIgnoreCase)
                   && name.Length > 0;
        }
        catch { return false; }
    }
}
