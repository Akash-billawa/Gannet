namespace Gannet.Core.Engine;

/// <summary>
/// Operator-added per-torrent tracker announce URLs. Kept separate
/// from the magnet's own announce list and from the global fallback
/// trackers list. Validation rule mirrors the aria2 option contract:
/// http/https/udp only, no commas, spaces or control characters.
/// </summary>
public static class TorrentTrackers
{
    private static readonly string[] AllowedSchemes = ["http", "https", "udp"];

    /// <summary>True when the line is a safe http/https/udp announce URL.</summary>
    public static bool IsValidAnnounce(string line)
    {
        var trimmed = (line ?? "").Trim();
        if (trimmed.Length == 0) return false;
        if (trimmed.Contains(',') || trimmed.Contains(' ') || trimmed.Any(char.IsControl)) return false;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
        return AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalize a Settings "trackers" text block (one per line; comma
    /// separators are also tolerated because the persisted format is
    /// comma-joined). Returns the order-preserving, case-insensitive
    /// deduplicated valid entries plus the invalid lines verbatim.
    /// </summary>
    public static (List<string> Normalized, List<string> Invalid) NormalizeBlock(string? text)
    {
        var normalized = new List<string>();
        var invalid = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (normalized, invalid);

        foreach (var raw in text.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IsValidAnnounce(raw))
            {
                invalid.Add(raw);
                continue;
            }
            if (normalized.Contains(raw, StringComparer.OrdinalIgnoreCase)) continue;
            normalized.Add(raw);
        }

        return (normalized, invalid);
    }

    /// <summary>
    /// Merge existing announce URLs (magnet tr= list or a previously
    /// persisted bt-tracker) with operator-added URLs. Duplicates are
    /// removed case-insensitively; order is preserved (existing first).
    /// </summary>
    public static List<string> Merge(IEnumerable<string>? existing, IEnumerable<string>? added)
    {
        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRange(IEnumerable<string>? source)
        {
            if (source is null) return;
            foreach (var raw in source)
            {
                var line = (raw ?? "").Trim();
                if (line.Length == 0) continue;
                if (!IsValidAnnounce(line)) continue;
                if (seen.Add(line)) merged.Add(line);
            }
        }

        AddRange(existing);
        AddRange(added);
        return merged;
    }
}
