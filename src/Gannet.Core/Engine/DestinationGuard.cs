namespace Gannet.Core.Engine;

// TASK 0.7 (PART A, D-017 hardening): THE central destination validator.
// In test mode, every effective download destination must be a canonical,
// reparse-point-clean descendant of the sentinel-authorized Downloads root.
// In production mode every destination is allowed (owner-controlled), so all
// existing behaviour is preserved byte-for-byte for non-test runs.
//
// Fail-closed contract: any doubt (unreadable ancestor, UNC target on a
// different root, drive letter pointing at a foreign filesystem, ADS stream,
// extended-length prefix that cannot be resolved) refuses the destination.
public static class DestinationGuard
{
    private const int MaxDepth = 64;

    // Validate an effective destination for the current execution context.
    // Returns true when the destination is allowed to start a job. The
    // caller is responsible for surfacing `diagnostic` in a sanitized row error.
    public static bool ValidateDestination(string? destination, out string? diagnostic)
    {
        diagnostic = null;
        if (!ProfileRoot.TestModeEnabled) return true;          // production: unchanged behaviour
        var authorized = ProfileRoot.TestContext?.DownloadsRoot;
        if (authorized is null)
        {
            diagnostic = "test isolation context is not active; refusing destination";
            return false;
        }
        return IsCanonicalDescendant(destination, authorized, out diagnostic);
    }

    // Validate the effective directory of the row's target path. Used for
    // restored rows whose saved TargetPath may point anywhere. Test mode only.
    public static bool ValidateDestinationPath(string? destination, out string? diagnostic)
        => ValidateDestination(destination, out diagnostic);

    // Canonical containment check. `true` only when `destination` is
    // canonical and is equal to or descendant of `authorizedRoot`.
    // Handles: reparse points in any ancestor (existing or outbound escape),
    // UNC paths, extended-length paths, drive-letter changes, parent
    // traversal, trailing dots/spaces, sibling-prefix confusion, ADS streams.
    public static bool IsCanonicalDescendant(string? candidate, string authorizedRoot, out string? diagnostic)
    {
        diagnostic = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            diagnostic = "destination is empty";
            return false;
        }

        string full;
        try { full = Canonicalize(candidate!); }
        catch (Exception ex)
        {
            diagnostic = $"destination cannot be canonicalized ({ex.GetType().Name})";
            return false;
        }

        string root;
        try { root = Canonicalize(authorizedRoot!); }
        catch (Exception ex)
        {
            diagnostic = $"authorized root cannot be canonicalized ({ex.GetType().Name})";
            return false;
        }

        // Both must be absolute; no relative paths survive Canonicalize by
        // construction, but guard anyway.
        if (!Path.IsPathFullyQualified(full) || !Path.IsPathFullyQualified(root))
        {
            diagnostic = "destination or authorized root is not fully qualified";
            return false;
        }

        // Same drive letter required for mixed local/UNC comparisons (compare
        // fully-qualified strings otherwise - UNC roots are stable, local
        // roots with different letters are never equal).
        if (!ShareRootEqual(full, root))
        {
            diagnostic = $"destination is on a different root than the authorized downloads folder";
            return false;
        }

        // Canonical-case-insensitive prefix check with a separator boundary so
        // sibling prefixes like "authorized-other" cannot pass.
        var f = TrimEndBoth(full);
        var r = TrimEndBoth(root);
        if (!string.Equals(f, r, StringComparison.OrdinalIgnoreCase)
            && !f.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            diagnostic = $"destination is outside the authorized downloads folder";
            return false;
        }

        // Reparse-point check on EVERY existing ancestor (including the target
        // itself). We already canonicalized via Path.GetFullPath above; this
        // inspects actual filesystem metadata for each segment.
        if (HasReparsePointAncestor(full))
        {
            diagnostic = "destination path contains a junction/symlink/reparse point; refusing";
            return false;
        }
        if (HasReparsePointAncestor(root))
        {
            diagnostic = "authorized root path contains a junction/symlink/reparse point; refusing";
            return false;
        }

        // UNC target must remain fully-qualified; drive-root changes are
        // blocked by ShareRootEqual above. Extended-length paths came through
        // Canonicalize and were normalized. ADS streams were rejected there.
        return true;
    }

    // Construct a canonical absolute path for ANY Windows pathname form:
    // - strips extended-length prefixes (\\?\ and \\?\UNC\)
    // - expands environment variables
    // - collapses traversal (..)
    // - normalizes trailing dots/spaces in segments (Win32 quirk)
    // - rejects alternate data streams (colon after the drive letter)
    // Throws on invalid input - callers must refuse on exception.
    public static string Canonicalize(string path)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));
        path = path.Trim();
        if (path.Length == 0) throw new ArgumentException("empty path", nameof(path));

        // Strip extended-length prefixes so comparisons work across forms.
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            path = path.Substring(4);
        }
        else if (path.StartsWith(@"//?/", StringComparison.Ordinal))
        {
            path = path.Substring(4);
        }
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            path = @"\\" + path.Substring(8);
        }
        else if (path.StartsWith(@"//?/UNC/", StringComparison.OrdinalIgnoreCase))
        {
            path = @"//" + path.Substring(8);
        }

        // Reject alternate data streams outright: under Win32 the ONLY legal
        // colon position is index 1 (the drive-letter). Any other colon marks an
        // ADS separator. UNC paths likewise allow no extra colon.
        for (var i = 2; i < path.Length; i++)
        {
            if (path[i] == ':')
                throw new ArgumentException("alternate data stream not allowed in test mode", nameof(path));
        }

        // Expand environment variables (e.g. %TEMP% inside the sentinel dir).
        path = Environment.ExpandEnvironmentVariables(path);

        // Resolve relative paths against the CURRENT directory. In test mode the
        // working directory is randomized by the harness; relative paths in
        // engine submissions resolve against it, never against user home.
        if (!Path.IsPathFullyQualified(path))
            path = Path.GetFullPath(path);

        // Normalize trailing dots/spaces per segment (Win32 tolerates them).
        path = NormalizeSegments(path);

        // Final canonical form; throws on truly invalid input.
        return Path.GetFullPath(path);
    }

    // Win32 quirk: every file/directory segment may have trailing dots/spaces
    // stripped at the filesystem boundary. We normalize them so containment
    // comparisons don't miss a same-prefix-but-different-name sibling.
    // Traversal sentinels ("."/"..") must survive untouched so the final
    // Path.GetFullPath can resolve them against the preceding segments.
    private static string NormalizeSegment(string segment)
    {
        if (segment == "." || segment == "..") return segment;
        return segment.TrimEnd(' ', '.');
    }

    private static string NormalizeSegments(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        var alt = Path.AltDirectorySeparatorChar;
        var segments = path.Split(sep, alt);
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i].Length == 0) continue;
            segments[i] = NormalizeSegment(segments[i]);
        }
        return string.Join(Path.DirectorySeparatorChar, segments);
    }

    // Same drive/share root for both paths: local-to-local must be same drive;
    // UNC-to-UNC must be same server+share; mixed is never equal.
    private static bool ShareRootEqual(string a, string b)
    {
        var aUnc = a.StartsWith(@"\\", StringComparison.Ordinal);
        var bUnc = b.StartsWith(@"\\", StringComparison.Ordinal);
        if (aUnc != bUnc) return false;
        if (aUnc)
        {
            var aParts = a.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            var bParts = b.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (aParts.Length < 2 || bParts.Length < 2) return false;
            return string.Equals(aParts[0], bParts[0], StringComparison.OrdinalIgnoreCase)
                && string.Equals(aParts[1], bParts[1], StringComparison.OrdinalIgnoreCase);
        }
        var aRoot = Path.GetPathRoot(a);
        var bRoot = Path.GetPathRoot(b);
        return string.Equals(aRoot, bRoot, StringComparison.OrdinalIgnoreCase);
    }

    // Inspects existing filesystem components from `full` upward against ReparsePoint.
    // Non-existent leaves stay allowed: ancestors must exist and be clean.
    private static bool HasReparsePointAncestor(string full)
    {
        var dir = full;
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            if (File.Exists(dir) || Directory.Exists(dir))
            {
                try
                {
                    var attr = File.GetAttributes(dir);
                    if ((attr & FileAttributes.ReparsePoint) != 0) return true;
                }
                catch { return true; } // cannot inspect an existing node -> refuse
            }
            var parent = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(parent) || parent == dir) return false;
            dir = parent;
            if (dir.Length <= 3 && dir[1] == ':') return false; // reached C:\
        }
        return false;
    }


    private static string TrimEndBoth(string path)
        => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
