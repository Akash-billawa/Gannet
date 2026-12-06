using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Engine;

// TASK 0.10 (D-006, spec page 17 / appendix): safe per-torrent opt-in for
// `bt-remove-unselected-file`. Everything in this guard is pure or local
// filesystem inspection - no aria2, no engine, no network.
//
// Guarantees:
//  - Full target paths of every unselected torrent file are RESOLVED and
//    CANONICALIZED before the option is ever enabled or submitted.
//  - No target may escape the authorized destination root.
//  - Case-insensitive collisions between two torrent files are refused.
//  - Invalid Windows names / reserved device names / traversal / absolute
//    escapes / unsafe reparse-point ancestors are refused.
//  - If ANY unselected target path already exists (file, directory or any
//    other filesystem object), or an ancestor cannot be inspected, the guard
//    returns NOT OK - the destructive option must not be applied.
public sealed record TorrentUnselectedTarget(
    int Index,
    string RelativePath,
    string ResolvedPath,
    long Size,
    bool Exists,
    bool IsReparsePoint,
    bool AncestorUnreadable);

public sealed record TorrentUnselectedGuardResult(
    bool Ok,
    string Diagnostic,
    int UnselectedCount,
    long UnselectedBytes,
    IReadOnlyList<TorrentUnselectedTarget> Targets,
    IReadOnlyList<string> BlockingReasons)
{
    public static TorrentUnselectedGuardResult Blocked(string diagnostic, IReadOnlyList<string> blockers) =>
        new(false, diagnostic, 0, 0, Array.Empty<TorrentUnselectedTarget>(), blockers);
}

public static class TorrentUnselectedFileGuard
{
    private static readonly Regex DriveAbsolute = new(@"^[A-Za-z]:", RegexOptions.Compiled);
    private static readonly Regex UncPrefix = new(@"^(\\\\|//)", RegexOptions.Compiled);

    // Sanitizes a torrent-declared path component per Windows rules. Mirrors
    // TorrentPreflight's reserved-name list so the guard and the preflight
    // share one notion of "unsafe". NTFS treats a name with trailing dots
    // and spaces stripped as the same object; the reserved-device check runs
    // on that form.
    private static string? ReservedComponentError(string component)
    {
        if (string.IsNullOrEmpty(component)) return "path contains an empty component";
        if (component == "." || component == "..") return "path contains a traversal component";
        if (component != component.Trim()) return $"component '{component}' has leading or trailing whitespace";
        if (component.EndsWith(' ') || component.EndsWith('.')) return $"component '{component}' ends with a space or dot";
        if (component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || component.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
            return $"component '{component}' contains an illegal or reserved character";
        var stripped = component.TrimEnd(' ', '.');
        if (stripped.Length == 0) return $"component '{component}' is empty after trailing dots/spaces are removed";
        // Reserved-device match: the portion before the first dot, with
        // trailing dots/spaces stripped, is compared against the list.
        var dot = stripped.IndexOf('.');
        var deviceName = (dot < 0 ? stripped : stripped.Substring(0, dot)).TrimEnd(' ', '.').ToUpperInvariant();
        if (deviceName is "CON" or "PRN" or "AUX" or "NUL")
            return $"component '{component}' uses a reserved Windows device name";
        for (var i = 1; i <= 9; i++)
        {
            if (deviceName == "COM" + i || deviceName == "LPT" + i)
                return $"component '{component}' uses a reserved Windows device name";
        }
        return null;
    }

    private static bool IsUnc(string path) => UncPrefix.IsMatch(path);
    private static bool IsDriveAbsolute(string path) => DriveAbsolute.IsMatch(path);

    // Splits the torrent-declared relative path, validates every component,
    // and joins it under the effective root. Returns the canonical absolute
    // path, or null when the path cannot be trusted.
    private static string? SafeResolve(string effectiveRoot, string relativePath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            error = "torrent file path is empty";
            return null;
        }

        var normalized = relativePath.Replace('\\', '/');
        if (IsDriveAbsolute(normalized) || IsUnc(normalized) || normalized.StartsWith('/'))
        {
            error = $"torrent file path '{relativePath}' is absolute or rooted";
            return null;
        }
        if (normalized.Contains(':'))
        {
            error = $"torrent file path '{relativePath}' contains a drive or stream separator";
            return null;
        }

        var segments = normalized.Split('/');
        var sb = new StringBuilder(effectiveRoot);
        if (!effectiveRoot.EndsWith(Path.DirectorySeparatorChar)) sb.Append(Path.DirectorySeparatorChar);
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            if (ReservedComponentError(seg) is { } componentError)
            {
                error = $"torrent file path '{relativePath}' is unsafe: {componentError}";
                return null;
            }
            if (i > 0) sb.Append(Path.DirectorySeparatorChar);
            sb.Append(seg);
        }
        var combined = sb.ToString();
        string full;
        try { full = Path.GetFullPath(combined); }
        catch (Exception ex)
        {
            error = $"torrent file path '{relativePath}' cannot be canonicalized ({ex.GetType().Name})";
            return null;
        }

        // Containment: the resolved path must remain inside the effective root.
        var root = Path.GetFullPath(effectiveRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullTrim = full.TrimEnd(Path.DirectorySeparatorChar);
        if (!fullTrim.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            error = $"torrent file path '{relativePath}' escapes the destination root";
            return null;
        }
        return full;
    }

    private static bool DirectoryHasReparsePointAncestor(string full)
    {
        var dir = Path.GetDirectoryName(full);
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return true;
                }
                catch
                {
                    return true; // exists but cannot be inspected -> fail closed
                }
            }
            // A non-existent ancestor cannot be a reparse point; keep climbing.
            var parent = Path.GetDirectoryName(dir);
            if (parent == dir) break;
            dir = parent;
        }
        return false;
    }

    // The effective root under which aria2 writes this torrent's files is
    // computed by the caller (multi-file torrent folder is row.TargetPath,
    // single-file torrents use the job directory); this guard only validates
    // the final target paths inside that root.
    public static string EffectiveRoot(string jobDirectory, string multiFileFolder, bool multiFile) =>
        multiFile
            ? Path.Combine(Path.GetFullPath(jobDirectory), multiFileFolder)
            : Path.GetFullPath(jobDirectory);

    // Resolves the unselected files of a torrent under the effective root.
    // Returns null-safe Result; UnselectedCount==0 is a valid "nothing to do".
    public static TorrentUnselectedGuardResult Evaluate(
        string effectiveRoot,
        IReadOnlyList<TorrentFileInfo>? allFiles,
        IEnumerable<int>? selectedIndices)
    {
        var blockers = new List<string>();

        if (string.IsNullOrWhiteSpace(effectiveRoot))
            return TorrentUnselectedGuardResult.Blocked("the effective destination root is not available", new[] { "effective destination root is empty" });

        if (allFiles is null || allFiles.Count == 0)
            return TorrentUnselectedGuardResult.Blocked(
                "the torrent file list is unknown; the destructive option cannot be verified",
                new[] { "torrent file list is unavailable" });

        var selected = new HashSet<int>(selectedIndices ?? Enumerable.Empty<int>());
        var unselected = allFiles
            .Where(f => !selected.Contains(f.Index))
            .OrderBy(f => f.Index)
            .ToList();

        if (unselected.Count == 0)
            return new TorrentUnselectedGuardResult(true, string.Empty, 0, 0,
                Array.Empty<TorrentUnselectedTarget>(), Array.Empty<string>());

        // Validate every unselected file resolves safely inside the effective root.
        var targets = new List<TorrentUnselectedTarget>();
        var seenCi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in unselected)
        {
            if (file.Length < 0)
            {
                blockers.Add($"file index {file.Index} has an invalid size");
                continue;
            }
            var resolved = SafeResolve(effectiveRoot, file.Path, out var error);
            if (resolved is null)
            {
                blockers.Add(error ?? $"file index {file.Index} has an unsafe path");
                continue;
            }
            if (!seenCi.Add(Path.GetFullPath(resolved).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()))
            {
                blockers.Add($"torrent file path '{file.Path}' collides case-insensitively with another torrent file");
                continue;
            }

            var exists = File.Exists(resolved) || Directory.Exists(resolved);
            var isReparse = DirectoryHasReparsePointAncestor(resolved);
            var ancestorUnreadable = false;
            try
            {
                var dir = Path.GetDirectoryName(resolved);
                while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    dir = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    _ = File.GetAttributes(dir);
            }
            catch
            {
                ancestorUnreadable = true;
            }

            targets.Add(new TorrentUnselectedTarget(
                file.Index, file.Path, resolved, Math.Max(file.Length, 0), exists, isReparse, ancestorUnreadable));
        }

        // Reparse-point / unreadable-ancestor check over the effective root itself.
        if (Directory.Exists(effectiveRoot))
        {
            try
            {
                if ((File.GetAttributes(effectiveRoot) & FileAttributes.ReparsePoint) != 0)
                    blockers.Add("the effective destination folder is a junction or symbolic link");
            }
            catch
            {
                blockers.Add("the effective destination folder cannot be inspected");
            }
        }

        foreach (var target in targets)
        {
            if (target.AncestorUnreadable)
                blockers.Add($"the ancestor of '{target.RelativePath}' cannot be inspected reliably");
            if (target.IsReparsePoint)
                blockers.Add($"an ancestor of '{target.RelativePath}' is a junction or symbolic link");
            if (target.Exists)
                blockers.Add($"an existing file or folder is in the way at '{target.RelativePath}'");
        }

        var bytes = targets.Sum(t => Math.Max(t.Size, 0));
        var unselectedBytes = bytes;

        if (blockers.Count > 0)
        {
            var diagnostic = $"enabling the destructive option is refused: {blockers.Count} unsafe condition(s) — " +
                             string.Join("; ", blockers.Take(4)) + (blockers.Count > 4 ? " …" : string.Empty);
            return TorrentUnselectedGuardResult.Blocked(diagnostic, blockers);
        }

        return new TorrentUnselectedGuardResult(
            true, string.Empty, unselected.Count, unselectedBytes, targets, Array.Empty<string>());
    }
}
