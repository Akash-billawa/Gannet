using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gannet.Core.Engine;

// TASK 0.54 (Feature F13 / B7, spec pages 2, 8, 18, 19, 23):
// Effective announce tiers. aria2 exposes the already-composed tier
// structure through tellStatus (bittorrent.announceList, string[][]):
// the torrent's native tiers first, then each bt-tracker entry as its
// own later tier, exclusions already applied (fallback entries are
// appended after exclusions run, so an exclusion cannot remove them).
// A correct offline computation reproduces exactly the same structure:
// exclusions against the NATIVE tiers first, then each fallback URI as
// its own singleton tier, even if that URI was also listed in the
// exclusion block. aria2 does not report per-tracker health, so this
// class deliberately carries no green/red status anywhere.
public static class TorrentEffectiveTiers
{
    public const string EffectiveTiersCaption =
        "Effective announce tiers (tried in tier order; aria2 does not report per-tracker health)";

    /// <summary>
    /// Parse a tellStatus result's <c>bittorrent.announceList</c> (string[][])
    /// into tiers. Tolerates missing/absent sections and non-array entries;
    /// malformed tiers are dropped, never guessed at.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> ParseFromTellStatusJson(JsonElement result)
    {
        var tiers = new List<IReadOnlyList<string>>();
        if (result.ValueKind != JsonValueKind.Object) return tiers;
        if (!result.TryGetProperty("bittorrent", out var bittorrent)
            || bittorrent.ValueKind != JsonValueKind.Object) return tiers;
        if (!bittorrent.TryGetProperty("announceList", out var announceList)
            || announceList.ValueKind != JsonValueKind.Array) return tiers;

        foreach (var tierElement in announceList.EnumerateArray())
        {
            if (tierElement.ValueKind != JsonValueKind.Array) continue;
            var urls = new List<string>();
            foreach (var entry in tierElement.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String)
                {
                    var value = entry.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) urls.Add(value);
                }
            }
            if (urls.Count > 0) tiers.Add(urls);
        }
        return tiers;
    }

    /// <summary>JsonNode overload (engine's TellStatusAsync returns JsonNode?).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> ParseFromTellStatusNode(JsonNode? node)
    {
        if (node is null) return Array.Empty<IReadOnlyList<string>>();
        using var doc = JsonDocument.Parse(node.ToJsonString());
        return ParseFromTellStatusJson(doc.RootElement);
    }

    /// <summary>
    /// Compute the effective tier structure a live engine would build.
    /// <paramref name="nativeTiers"/> is the .torrent descriptor's announce
    /// list (tiers in BEP 12 order). For private torrents the native tiers
    /// are returned verbatim (zero exclusions/fallbacks). For public
    /// torrents exclusions are applied to the native tiers first (a "*" line
    /// clears every native tier), then each deduplicated valid fallback URI
    /// is appended as its own singleton tier - even if it was excluded from
    /// the native tiers.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> ComputeEffectiveTiers(
        IReadOnlyList<IReadOnlyList<string>> nativeTiers,
        string? excludedTrackersBlock,
        string? fallbackTrackersBlock,
        bool isPrivate)
    {
        ArgumentNullException.ThrowIfNull(nativeTiers);

        if (isPrivate)
        {
            return nativeTiers.Select(tier => (IReadOnlyList<string>)tier.ToList()).ToList();
        }

        var exclusions = ParseExclusions(excludedTrackersBlock);
        var result = new List<IReadOnlyList<string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!exclusions.ClearsAllNatives)
        {
            foreach (var tier in nativeTiers)
            {
                var kept = tier.Where(uri => !exclusions.Uris.Contains(uri)).ToList();
                if (kept.Count == 0) continue;
                result.Add(kept);
                foreach (var uri in kept) seen.Add(uri);
            }
        }

        // Fallbacks are added AFTER exclusions run - an exclusion cannot
        // remove them (spec, page 8). Each is its own later tier.
        var (fallback, _) = TorrentTrackers.NormalizeBlock(fallbackTrackersBlock);
        foreach (var uri in fallback)
        {
            if (!seen.Add(uri)) continue;
            result.Add(new[] { uri });
        }

        return result;
    }

    private static (bool ClearsAllNatives, HashSet<string> Uris) ParseExclusions(string? excludedBlock)
    {
        var uris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clearsAll = false;
        if (string.IsNullOrWhiteSpace(excludedBlock)) return (false, uris);
        foreach (var raw in excludedBlock.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(raw, "*", StringComparison.Ordinal)) clearsAll = true;
            else if (TorrentTrackers.IsValidAnnounce(raw)) uris.Add(raw);
        }
        return (clearsAll, uris);
    }

    /// <summary>
    /// Deterministic display lines, one per tier, e.g. "Tier 1: a, b" /
    /// "Tier 2: c". No health/status claims of any kind.
    /// </summary>
    public static string FormatTiersForDisplay(IReadOnlyList<IReadOnlyList<string>> tiers)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        if (tiers.Count == 0) return "(no tiers)";
        var sb = new StringBuilder();
        for (var i = 0; i < tiers.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append("Tier ").Append(i + 1).Append(": ").Append(string.Join(", ", tiers[i]));
        }
        return sb.ToString();
    }
}
