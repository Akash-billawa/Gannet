using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.Engine;

// Fail-closed validation for isolated test runs (TASK 0.6, D-017).
// Every rejection path returns a single human-readable diagnostic; silently
// falling back to the production profile is impossible by construction.
public static class IsolationGuard
{
    public static string AuthorizedTestRoot => Path.Combine(Path.GetTempPath(), "Gannet-TestRuns");

    public static string AuthorizedRunRoot(string runId) => Path.Combine(AuthorizedTestRoot, runId);

    // Validates a requested profile directory against the fully-resolved
    // contract and, if valid, returns the isolation context.
    public static bool Validate(string requestedProfile, out TestIsolationContext? context, out string? diagnostic)
    {
        context = null;
        diagnostic = null;

        if (string.IsNullOrWhiteSpace(requestedProfile))
            return Refuse("test profile path is empty", out diagnostic);

        string full;
        try { full = Path.GetFullPath(requestedProfile); }
        catch { return Refuse("test profile path is not a valid absolute path", out diagnostic); }

        // Reject any reparse-point component before any trust is extended.
        if (HasReparsePointSegment(full))
            return Refuse("test profile path contains a junction/symlink/reparse point; refusing", out diagnostic);

        // The sentinel must exist and must be a plain file (not a reparse point).
        var sentinelPath = Path.Combine(full, ProfileRoot.SentinelFileName);
        if (!File.Exists(sentinelPath))
            return Refuse("test profile has no isolation sentinel (test-run.json); refusing", out diagnostic);
        if (IsReparsePoint(sentinelPath))
            return Refuse("isolation sentinel is a reparse point; refusing", out diagnostic);

        TestRunMarker? marker;
        string sentinelText;
        try
        {
            var fi = new FileInfo(sentinelPath);
            if (fi.Length <= 0 || fi.Length > 64 * 1024)
                return Refuse("isolation sentinel has an implausible size; refusing", out diagnostic);
            sentinelText = File.ReadAllText(sentinelPath);
            marker = JsonSerializer.Deserialize<TestRunMarker>(sentinelText);
        }
        catch (Exception ex) { return Refuse($"isolation sentinel is unreadable ({ex.GetType().Name}); refusing", out diagnostic); }
        if (marker is null)
            return Refuse("isolation sentinel deserialized to null; refusing", out diagnostic);

        // Marker content checks
        if (marker.Schema != ProfileRoot.SentinelSchema)
            return Refuse($"isolation sentinel schema {marker.Schema} is not supported (expected {ProfileRoot.SentinelSchema}); refusing", out diagnostic);
        if (!string.Equals(marker.TestMode, "true", StringComparison.OrdinalIgnoreCase))
            return Refuse("isolation sentinel does not declare testMode=true; refusing", out diagnostic);
        if (!IsValidRunId(marker.RunId))
            return Refuse("isolation sentinel runId is missing or malformed; refusing", out diagnostic);
        if (string.IsNullOrWhiteSpace(marker.Harness))
            return Refuse("isolation sentinel declares no harness identity; refusing", out diagnostic);
        if (!DateTimeOffset.TryParse(marker.CreatedUtc, out var createdUtc))
            return Refuse("isolation sentinel createdUtc is missing or malformed; refusing", out diagnostic);
        if (createdUtc > DateTimeOffset.UtcNow.AddMinutes(5))
            return Refuse("isolation sentinel createdUtc is implausibly in the future; refusing", out diagnostic);

        // The profile path must equal the authorized run root exactly.
        var expectedRoot = AuthorizedRunRoot(marker.RunId!);
        if (!PathsEqual(full, expectedRoot))
            return Refuse($"test profile root does not match the authorized run root ({expectedRoot}); refusing", out diagnostic);

        // The sentinel's own declared root must match too (defends truncated files).
        if (!string.IsNullOrWhiteSpace(marker.ProfileRoot)
            && !PathsEqual(Path.GetFullPath(marker.ProfileRoot!), full))
            return Refuse("isolation sentinel profileRoot does not match the profile argument; refusing", out diagnostic);

        // Never refuse to live over the production profile, even across drive letters.
        if (PathsEqual(full, ProductionRootCanonical()))
            return Refuse("test profile resolves to the production profile; refusing", out diagnostic);
        if (PathContains(full, ProductionRootCanonical()))
            return Refuse("test profile is inside the production profile; refusing", out diagnostic);
        if (PathContains(ProductionRootCanonical(), full))
            return Refuse("production profile is inside the test profile; refusing", out diagnostic);

        // Hard blocklist: never a test root inside user-facing or system directories.
        // The authorized run root itself (validated above by exact run-id equality,
        // sentinel checks and reparse-point rejection) is exempt by construction -
        // Path.GetTempPath() commonly lives under %LOCALAPPDATA%\Temp.
        var trustedAuthorizedRoot = AuthorizedRunRoot(marker.RunId!);
        if (!PathContains(trustedAuthorizedRoot, full))
        {
            foreach (var blocked in BlockedRoots())
            {
                if (PathContains(full, blocked))
                    return Refuse($"test profile resolves inside a protected location ({blocked}); refusing", out diagnostic);
            }
        }

        // Downloads / sessions / cache / journal / logs / evidence must all live inside the run root.
        var downloadsRoot = ResolveChild(full, marker.DownloadsRoot, "downloads");
        var sessionRoot  = ResolveChild(full, marker.SessionsRoot, "sessions");
        var metaRoot     = ResolveChild(full, marker.MetadataCacheRoot, "cache\\metadata");
        var journalRoot  = ResolveChild(full, marker.JournalRoot, "journal");
        var logsRoot     = ResolveChild(full, marker.LogsRoot, "logs");
        var evidenceRoot = ResolveChild(full, marker.EvidenceRoot, "evidence");
        if (downloadsRoot is null || sessionRoot is null || metaRoot is null || journalRoot is null || logsRoot is null || evidenceRoot is null)
            return Refuse("one of the sentinel-declared roots is invalid or escapes the run root; refusing", out diagnostic);

        if (PathsEqual(downloadsRoot, UserDownloadsRoot() ?? string.Empty)
            || PathContains(UserDownloadsRoot() ?? "\0", downloadsRoot)
            || PathContains(UserDownloadsRoot() ?? "\0", downloadsRoot + Path.DirectorySeparatorChar))
            return Refuse("download destination resolves to the user's Downloads folder; refusing", out diagnostic);

        context = new TestIsolationContext(
            ProfileRoot: full,
            DownloadsRoot: downloadsRoot,
            MetadataCacheRoot: metaRoot,
            SessionsRoot: sessionRoot,
            JournalRoot: journalRoot,
            LogsRoot: logsRoot,
            EvidenceRoot: evidenceRoot,
            RunId: marker.RunId!,
            Harness: marker.Harness!,
            CreatedUtc: createdUtc);
        return true;
    }

    public static TestIsolationContext CreateIsolatedProfile(string runId, string? harness = null)
    {
        if (!IsValidRunId(runId)) runId = Guid.NewGuid().ToString("N");
        var root = AuthorizedRunRoot(runId);
        Directory.CreateDirectory(Path.Combine(root, "downloads"));
        Directory.CreateDirectory(Path.Combine(root, "cache", "metadata"));
        Directory.CreateDirectory(Path.Combine(root, "sessions"));
        Directory.CreateDirectory(Path.Combine(root, "journal"));
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        Directory.CreateDirectory(Path.Combine(root, "evidence"));
        var createdUtc = DateTimeOffset.UtcNow;
        var marker = new TestRunMarker
        {
            Schema = ProfileRoot.SentinelSchema,
            TestMode = "true",
            RunId = runId,
            ProfileRoot = root,
            DownloadsRoot = Path.Combine(root, "downloads"),
            MetadataCacheRoot = Path.Combine(root, "cache", "metadata"),
            SessionsRoot = Path.Combine(root, "sessions"),
            JournalRoot = Path.Combine(root, "journal"),
            LogsRoot = Path.Combine(root, "logs"),
            EvidenceRoot = Path.Combine(root, "evidence"),
            Harness = harness ?? "gannet-test-isolation",
            CreatedUtc = createdUtc.ToString("o"),
        };
        var sentinelPath = Path.Combine(root, ProfileRoot.SentinelFileName);
        File.WriteAllText(sentinelPath, JsonSerializer.Serialize(marker, new JsonSerializerOptions { WriteIndented = true }));
        return new TestIsolationContext(root, marker.DownloadsRoot!, marker.MetadataCacheRoot!, marker.SessionsRoot!,
            marker.JournalRoot!, marker.LogsRoot!, marker.EvidenceRoot!, runId, marker.Harness!, createdUtc);
    }

    private static bool Refuse(string message, out string? diagnostic)
    {
        diagnostic = message;
        return false;
    }

    private static bool PathsEqual(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                    Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                    StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    // True if `outer` is the same as or an ancestor of `inner`.
    private static bool PathContains(string outer, string inner)
    {
        if (string.IsNullOrEmpty(outer) || string.IsNullOrEmpty(inner)) return false;
        try
        {
            outer = Path.GetFullPath(outer).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            inner = Path.GetFullPath(inner).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(outer, inner, StringComparison.OrdinalIgnoreCase)) return true;
            return inner.StartsWith(outer + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || inner.StartsWith(outer + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // Returns a full path under fullRoot for a sentinel-declared child, or null on any violation.
    private static string? ResolveChild(string root, string? declared, string fallbackChild)
    {
        var path = declared;
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(root, fallbackChild.Replace('\\', Path.DirectorySeparatorChar));
        try { path = Path.GetFullPath(path); }
        catch { return null; }
        if (!PathContains(root, path)) return null;
        if (PathsEqual(path, root)) return null;
        if (IsReparsePoint(path)) return null;
        return path;
    }

    private static string ProductionRootCanonical()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gannet");

    private static string? UserDownloadsRoot()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "Downloads");
    }

    private static IEnumerable<string> BlockedRoots()
    {
        string?[] candidates =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "\0", "Downloads"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "\0", "Documents"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ?? "\0", "Desktop"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System)) ?? "C:\\",
            "C:\\Windows",
            "C:\\Program Files",
            "C:\\Program Files (x86)",
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c)) yield return c;
    }

    private static bool HasReparsePointSegment(string fullPath)
    {
        var dir = fullPath;
        for (var depth = 0; depth < 40; depth++)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            var parent = Path.GetDirectoryName(dir);
            if (parent == dir || parent is null) return false;
            dir = parent;
            try { if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) return true; }
            catch { return true; }  // cannot inspect -> refuse
            if (dir.Length <= 3) return false; // reached a drive root like "C:\"
        }
        return false;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return attrs.HasFlag(FileAttributes.ReparsePoint);
        }
        catch { return true; }
    }

    private static bool IsValidRunId(string? runId)
        => !string.IsNullOrWhiteSpace(runId)
           && runId!.Length == 32
           && runId.All(c => Uri.IsHexDigit(c));

    private sealed class TestRunMarker
    {
        public int Schema { get; set; }
        public string? TestMode { get; set; }
        public string? RunId { get; set; }
        public string? ProfileRoot { get; set; }
        public string? DownloadsRoot { get; set; }
        public string? MetadataCacheRoot { get; set; }
        public string? SessionsRoot { get; set; }
        public string? JournalRoot { get; set; }
        public string? LogsRoot { get; set; }
        public string? EvidenceRoot { get; set; }
        public string? Harness { get; set; }
        public string? CreatedUtc { get; set; }
    }
}
