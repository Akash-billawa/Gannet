using System.Globalization;
using System.Text;

namespace Gannet.Core.Engine;

// Strict parser for magnet URIs (magnet:?xt=urn:btih:<infohash>[&dn=...][&xl=...][&tr=...]).
// Only the BitTorrent v1 URN is recognized; anything else fails closed.
public readonly record struct MagnetLinkInfo(
    string Raw,             // the original URI string
    string InfoHash,        // lowercase hex (sha1/sha256) or base32 (btih)
    string? DisplayName,    // dn parameter, sanitized; null when absent/empty
    long? ExactLength,      // xl parameter in bytes; null when absent/invalid
    IReadOnlyList<string> Trackers);

public static class MagnetLink
{
    public const string Scheme = "magnet";

    private static readonly char[] PathLike = ['/', '\\'];

    public static bool IsMagnet(Uri? uri) =>
        uri is not null && string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase);

    public static bool IsMagnet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        return t.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);
    }

    // Strict parse. Returns false and sets error for anything that is not a
    // well-formed v1 btih magnet.
    public static bool TryParse(string? text, out MagnetLinkInfo info, out string? error)
    {
        info = default;
        error = null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            error = "The magnet link is not a valid URI.";
            return false;
        }
        if (!IsMagnet(uri))
        {
            error = "The link does not use the magnet: scheme.";
            return false;
        }
        var query = uri.Query;
        if (query.Length == 0)
        {
            error = "The magnet link carries no parameters (missing xt=urn:btih:...).";
            return false;
        }
        // Strip the leading "?" aria2 would also accept, split on '&'.
        if (query.StartsWith('?')) query = query[1..];
        var rawParams = SplitParams(query);
        string? infoHashHex = null;
        string? displayName = null;
        long? exactLength = null;
        var trackers = new List<string>();
        foreach (var (key, value) in rawParams)
        {
            // TASK 0.45 (Feature F4 / A4): xt and indexed xt.N parameters carry
            // BEP 52 v2 (btmh) or v1 (btih) topics, in either order. btmh
            // parameters are skipped (aria2 cannot use them but they must not
            // break hybrid magnets); the btih topic in ANY order is what aria2
            // resolves. Unknown URN namespaces still fail closed.
            if (IsXtKey(key))
            {
                var isBtmh = value.StartsWith("urn:btmh:", StringComparison.OrdinalIgnoreCase);
                if (isBtmh)
                {
                    // A v2 topic carries no v1 information; ignore it. A btmh-
                    // ONLY magnet still fails below at infoHashHex == null.
                    continue;
                }
                if (!TryParseBtih(value, out var hash, out var hashError))
                {
                    error = hashError;
                    return false;
                }
                // Last btih topic wins (matches the previous xt overwrite semantics).
                infoHashHex = hash;
                continue;
            }
            if (string.Equals(key, "dn", StringComparison.OrdinalIgnoreCase))
            {
                // Percent-decoded display name; path separators are dropped so
                // a hostile dn cannot redirect the save target.
                var decoded = Uri.UnescapeDataString(value.Replace('+', ' '));
                displayName = SanitizeDisplayName(decoded);
                continue;
            }
            if (string.Equals(key, "xl", StringComparison.OrdinalIgnoreCase))
            {
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var xl)
                    && xl >= 0)
                    exactLength = xl;
                // A malformed xl is ignored (not fatal); aria2 will report the
                // true length from the swarm on connect.
                continue;
            }
            if (string.Equals(key, "tr", StringComparison.OrdinalIgnoreCase))
            {
                var decoded = Uri.UnescapeDataString(value);
                if (decoded.Length > 0 && Uri.TryCreate(decoded, UriKind.Absolute, out var trUri)
                    && (trUri.Scheme is "udp" or "http" or "https" or "ws" or "wss"))
                {
                    trackers.Add(decoded);
                }
                continue;
            }
        }
        if (infoHashHex is null)
        {
            error = "The magnet link carries no btih (BitTorrent v1) infohash. Only BitTorrent v1 magnets are supported.";
            return false;
        }
        info = new MagnetLinkInfo(
            text!.Trim(),
            infoHashHex.ToLowerInvariant(),
            displayName,
            exactLength,
            trackers);
        return true;
    }

    // The filename aria2 would write by default: dn if set and safe, else a
    // bounded hash label. Payload index/ordering comes from the swarm.
    public static string PayloadNameFor(MagnetLinkInfo info) =>
        !string.IsNullOrWhiteSpace(info.DisplayName)
            ? info.DisplayName!
            : $"magnet-{info.InfoHash[..12]}";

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

    // Splits a magnet query string into (decoded-name, raw-value) pairs.
    // Magnet URIs use '&' as a param separator and percent-encoding everywhere
    // else; '+' in values is treated literally (RFC 3986 §3.4).
    private static IEnumerable<(string key, string value)> SplitParams(string query)
    {
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = Uri.UnescapeDataString(part[..eq].Replace('+', ' '));
            var value = part[(eq + 1)..]; // raw, decoded lazily so the '+' in dn survives where needed
            yield return (key.Trim(), value.Trim());
        }
    }

    private static bool TryParseBtih(string value, out string? hashHex, out string? error)
    {
        hashHex = null;
        error = null;
        var v = value.Trim();
        // v1 URN: urn:btih:<32 base32 | 40 hex | 64 hex> (case-insensitive).
        const string prefix = "urn:btih:";
        if (!v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Torrent URN type '{(v.Length >= 7 ? v[..7] : v)}' is not btih. Only BitTorrent v1 magnets are supported.";
            return false;
        }
        var hash = v[prefix.Length..];
        // btih is case-insensitive hex (sha1) or base32 (RFC 4648).
        hashHex = NormalizeHash(hash);
        if (hashHex is null)
        {
            error = "The magnet link's btih infohash is neither 32-char base32 nor 40/64-char hex.";
            return false;
        }
        return true;
    }

    private static string? NormalizeHash(string hash)
    {
        if (hash.Length == 32 && IsBase32(hash)) return Base32ToHex(hash);
        if (hash.Length == 40 && IsHex40(hash)) return hash.ToLowerInvariant();
        if (hash.Length == 64 && IsHex40(hash)) return hash.ToLowerInvariant();
        return null;
    }

    private static bool IsBase32(string hash)
    {
        foreach (var c in hash.ToUpperInvariant())
        {
            if (!((c is >= 'A' and <= 'Z') || (c is >= '2' and <= '7'))) return false;
        }
        return true;
    }

    private static string? Base32ToHex(string base32)
    {
        // RFC 4648 base32 → RFC 4648 hex, same bit layout as SHA-1.
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var upper = base32.ToUpperInvariant();
        var bits = 0;
        var buffer = 0;
        var bytes = new List<byte>(20);
        foreach (var c in upper)
        {
            var index = alphabet.IndexOf(c);
            if (index < 0) return null;
            buffer = (buffer << 5) | index;
            bits += 5;
            while (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)((buffer >> bits) & 0xFF));
            }
        }
        return Convert.ToHexString(bytes.ToArray()).ToLowerInvariant();
    }

    private static bool IsHex40(string hash)
    {
        foreach (var c in hash)
        {
            if (!IsHex(c)) return false;
        }
        return true;
    }

    private static bool IsHex(char c) =>
        (c is >= '0' and <= '9') || (c is >= 'a' and <= 'f') || (c is >= 'A' and <= 'F');

    private static string? SanitizeDisplayName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        // Drop every path-like segment; the name is a single file name.
        var idx = name.IndexOfAny(PathLike);
        var tail = idx >= 0 ? name[(idx + 1)..] : name;
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(tail.Length);
        foreach (var c in tail)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 || c == '\0' ? '_' : c);
        }
        var sanitized = builder.ToString().Trim('.', ' ');
        if (sanitized.Length == 0) return null;
        // Windows paths/names are bounded at 260 total — keep the leaf sane.
        return sanitized.Length > 200 ? sanitized[..200] : sanitized;
    }
}
