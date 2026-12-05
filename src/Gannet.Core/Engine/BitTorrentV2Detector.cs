namespace Gannet.Core.Engine;

// TASK 0.45 (Feature F4 / A4, spec page 17 "What aria2 cannot do?"):
// BitTorrent v2-only detection and explicit refusal.
//
// Why this exists: aria2 1.37 has no piece layer for BEP 52 single-mode v2.
// A v2-only .torrent (meta version = 2, no v1 pieces) or a btmh-only magnet
// would leave the metadata probe and the payload job spinning forever with no
// honest diagnostic. Gannet must instead detect the shape up front and refuse
// with the exact spec message.
//
// Hard boundary (spec): Hybrid v1+v2 artifacts carry valid v1 capabilities
// (non-empty pieces / btih) and are fully supported - they are NEVER refused
// by this detector.
public static class BitTorrentV2Detector
{
    // The exact spec message. The UI/status rows discriminate on the
    // front-and-center substring below (do not shorten it).
    public const string NotSupportedMessage =
        "Not supported by the download engine (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces).";

    public static bool IsNotSupportedMessage(string? text)
        => !string.IsNullOrEmpty(text)
            && text.Contains("Not supported by the download engine", StringComparison.Ordinal);

    // Deterministic verdict for magnet URIs. True only when:
    //   - the URI uses the magnet: scheme, and
    //   - at least one xt parameter starts with urn:btmh:, and
    //   - ZERO xt parameters start with urn:btih:.
    // Parameter parsing is URL-decoded and case-insensitive; xt, xt.0, xt.1,
    // xt.2 ... are all recognized ("xt" optionally followed by ".<digits>").
    // A hybrid magnet (btmh + btih, in EITHER order) returns false.
    public static bool IsV2OnlyMagnet(string? uri)
    {
        if (!MagnetLink.IsMagnet(uri)) return false;

        var btmh = 0;
        var btih = 0;
        foreach (var (key, value) in MagnetQueryParams(uri))
        {
            if (!IsXtKey(key)) continue;
            var v = value.TrimStart();
            if (v.StartsWith("urn:btmh:", StringComparison.OrdinalIgnoreCase))
            {
                btmh++;
            }
            else if (v.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase))
            {
                btih++;
            }
        }
        return btmh > 0 && btih == 0;
    }

    private static bool IsXtKey(string key)
    {
        if (string.Equals(key, "xt", StringComparison.OrdinalIgnoreCase)) return true;
        if (key.Length > 3
            && string.Equals(key[..3], "xt.", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 3; i < key.Length; i++)
            {
                if (key[i] is < '0' or > '9') return false;
            }
            return true;
        }
        return false;
    }

    // Splits a magnet's query into (key, value) pairs with URL-decoding.
    // Deterministic; never throws; unrecognized or malformed pairs are skipped.
    private static IEnumerable<(string Key, string Value)> MagnetQueryParams(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) yield break;
        var query = uri.Trim();
        var q = query.IndexOf('?');
        if (q < 0 || q == query.Length - 1) yield break;
        var queryPart = query[(q + 1)..];
        foreach (var rawPair in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = rawPair.IndexOf('=');
            if (eq <= 0) continue;
            var key = DecodePart(rawPair[..eq]);
            var value = DecodePart(rawPair[(eq + 1)..]);
            if (key is null || value is null) continue;
            yield return (key, value);
        }
    }

    private static string? DecodePart(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));
        }
        catch
        {
            return null;
        }
    }
}
