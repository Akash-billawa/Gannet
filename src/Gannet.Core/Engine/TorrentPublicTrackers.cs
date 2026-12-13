namespace Gannet.Core.Engine;

/// <summary>
/// Curated high-reputation open BitTorrent trackers and global DHT bootstrap nodes
/// to ensure fast peer discovery for bare, trackerless magnet links.
/// </summary>
public static class TorrentPublicTrackers
{
    /// <summary>
    /// High-availability open BitTorrent trackers.
    /// </summary>
    public static readonly IReadOnlyList<string> Trackers = new[]
    {
        "udp://tracker.opentrackr.org:1337/announce",
        "udp://open.stealth.si:80/announce",
        "udp://tracker.torrent.eu.org:451/announce",
        "udp://tracker.openbittorrent.com:6969/announce",
        "udp://exodus.desync.com:6969/announce",
        "udp://explodie.org:6969/announce",
        "http://tracker.openbittorrent.com:80/announce",
        "https://opentracker.i2p.rocks:443/announce"
    };

    /// <summary>
    /// Global DHT bootstrap router endpoints.
    /// </summary>
    public static readonly IReadOnlyList<string> DhtBootstrapNodes = new[]
    {
        "router.bittorrent.com:6881",
        "dht.transmissionbt.com:6881",
        "router.utorrent.com:6881",
        "dht.aelitis.com:6881"
    };

    /// <summary>
    /// Ensures that a magnet URI has tracker endpoints.
    /// If the magnet link is bare (carries no &amp;tr= parameters), public fallback trackers
    /// are appended to ensure immediate discovery. If it already carries trackers (e.g. private tracker magnets),
    /// it is returned unmodified.
    /// </summary>
    public static string EnsureTrackers(string magnetUri)
        => EnsureTrackers(magnetUri, addPublicTrackers: true);

    /// <summary>
    /// Opt-out-aware overload. When <paramref name="addPublicTrackers"/> is
    /// false the magnet is returned byte-for-byte unchanged, so a user who
    /// disables discovery augmentation never has trackers injected.
    /// </summary>
    public static string EnsureTrackers(string magnetUri, bool addPublicTrackers)
    {
        if (string.IsNullOrWhiteSpace(magnetUri)) return magnetUri;
        if (!addPublicTrackers) return magnetUri;

        // If it already carries tracker parameters, do not modify or inject public trackers
        // (preserves private tracker semantics and link authenticity).
        if (HasTrackers(magnetUri))
        {
            return magnetUri;
        }

        var sb = new System.Text.StringBuilder(magnetUri);
        var separator = magnetUri.Contains('?') ? '&' : '?';

        foreach (var tracker in Trackers)
        {
            sb.Append(separator);
            separator = '&';
            sb.Append("tr=");
            sb.Append(Uri.EscapeDataString(tracker));
        }

        return sb.ToString();
    }

    /// <summary>True when the magnet already carries at least one tr= value.</summary>
    public static bool HasTrackers(string? magnetUri)
        => !string.IsNullOrWhiteSpace(magnetUri)
           && magnetUri.Contains("tr=", StringComparison.OrdinalIgnoreCase);
}
