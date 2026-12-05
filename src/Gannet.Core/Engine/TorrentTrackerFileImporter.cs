using System.Text;

namespace Gannet.Core.Engine;

// TASK 0.54 (Feature F13 / B7, spec pages 8, 18, 19, 23):
// "Fallback trackers ... Accept a pasted list or a file, remove
// duplicates, validate each URI." This importer reads a tracker list
// FILE (one URI per line, '#' comments and blank lines stripped) and
// merges it with the text already in the settings box. Any malformed
// line fails the import with field-level detail and returns the
// caller an empty Merged list so the existing box text is never
// corrupted.

public sealed class TorrentTrackerImportResult
{
    public bool IsValid { get; }
    public IReadOnlyList<string> Merged { get; }
    public IReadOnlyList<string> InvalidEntries { get; }
    public string? ErrorMessage { get; }

    private TorrentTrackerImportResult(bool isValid, IReadOnlyList<string> merged, IReadOnlyList<string> invalidEntries, string? errorMessage)
    {
        IsValid = isValid;
        Merged = merged;
        InvalidEntries = invalidEntries;
        ErrorMessage = errorMessage;
    }

    public static TorrentTrackerImportResult Ok(IReadOnlyList<string> merged) =>
        new(true, merged, Array.Empty<string>(), null);

    public static TorrentTrackerImportResult Invalid(IReadOnlyList<string> invalidEntries, string message) =>
        new(false, Array.Empty<string>(), invalidEntries, message);

    public static TorrentTrackerImportResult Error(string message) =>
        new(false, Array.Empty<string>(), Array.Empty<string>(), message);
}

public static class TorrentTrackerFileImporter
{
    /// <summary>Spec: refuse absurdly large files cleanly.</summary>
    public const long MaxFileSizeBytes = 1024 * 1024; // 1 MiB

    /// <summary>
    /// Import a tracker list file. <paramref name="existingBlock"/> is the
    /// current box content (comma-split tolerated like the persisted form).
    /// <paramref name="allowWildcardStar"/> permits a single "*" line (Excluded
    /// trackers only). On any invalid line, the import fails atomically:
    /// <see cref="TorrentTrackerImportResult.InvalidEntries"/> carries the
    /// offending lines, and the caller keeps the existing box untouched.
    /// </summary>
    public static TorrentTrackerImportResult ImportFromFile(string filePath, string? existingBlock, bool allowWildcardStar = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        var info = new FileInfo(filePath);
        if (!info.Exists)
        {
            return TorrentTrackerImportResult.Error($"File not found: {filePath}");
        }
        if (info.Length > MaxFileSizeBytes)
        {
            return TorrentTrackerImportResult.Error(
                $"File is too large ({info.Length:N0} bytes). The limit is {MaxFileSizeBytes / (1024 * 1024)} MiB.");
        }

        string text;
        try
        {
            text = File.ReadAllText(filePath, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            return TorrentTrackerImportResult.Error($"Could not read the file: {ex.Message}");
        }

        var fileLines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith('#'))
            .ToList();

        var existingLines = (existingBlock ?? string.Empty)
            .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var invalid = new List<string>();
        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in existingLines.Concat(fileLines))
        {
            if (!IsAcceptableLine(line, allowWildcardStar))
            {
                invalid.Add(line);
                continue;
            }
            if (!seen.Add(line)) continue;
            merged.Add(line);
        }

        if (invalid.Count > 0)
        {
            var shown = invalid.Take(5).ToList();
            var detail = string.Join(", ", shown);
            if (invalid.Count > shown.Count) detail += $" ... (+{invalid.Count - shown.Count} more)";
            return TorrentTrackerImportResult.Invalid(
                invalid,
                $"Invalid announce URLs: {detail}. Only http, https and udp URLs are allowed (wildcard '*' only in Excluded trackers).");
        }

        return TorrentTrackerImportResult.Ok(merged);
    }

    private static bool IsAcceptableLine(string line, bool allowWildcardStar)
        => (allowWildcardStar && string.Equals(line, "*", StringComparison.Ordinal))
           || TorrentTrackers.IsValidAnnounce(line);
}
