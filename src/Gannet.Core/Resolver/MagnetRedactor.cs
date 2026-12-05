using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1): magnet URIs carry tr= announce URLs that may embed passkeys.
// This redactor enforces "infohash only on disk": raw magnet strings, tracker
// queries and passkeys never reach the journal, cache, export or screenshots.
public static class MagnetRedactor
{
    private static readonly Regex TrackerUrl = new(@"(https?|udp|wss?)://[^\s&]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Btih = new(@"(?:xt=urn:btih:)([0-9a-zA-Z]{32,64})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Returns the normalized infohash from a magnet or null when malformed.
    public static string? InfoHashOnly(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = Btih.Match(raw);
        if (m.Success) return TorrentInfoHash.Normalize(m.Groups[1].Value);
        // A bare 40/64-char hex infohash (e.g. from TorrentPreview.InfoHashHex).
        var normalized = TorrentInfoHash.Normalize(raw);
        if (normalized is not null) return normalized;
        return MagnetLink.TryParse(raw, out var info, out _) ? TorrentInfoHash.Normalize(info.InfoHash) : null;
    }

    // Reduce a tracker URL to scheme://host:port (no path, query or fragment).
    public static string ReduceTracker(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "[REDACTED]";
            var port = u.IsDefaultPort ? string.Empty : ":" + u.Port;
            return u.Scheme + "://" + u.Host + port;
        }
        catch { return "[REDACTED]"; }
    }

    // Redact any string that might contain a magnet / tracker / passkey.
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = Btih.Replace(text, "xt=urn:btih:[INFOHASH]");
        s = TrackerUrl.Replace(s, m => ReduceTracker(m.Value));
        return JournalRedactor.Redact(s);
    }

    // Build a screenshot-safe one-line label for a magnet (short hash only).
    public static string SafeLabel(string? raw, int hashChars = 10)
    {
        var hash = InfoHashOnly(raw);
        return hash is null ? "[invalid-magnet]" : "magnet:" + hash[..Math.Min(hashChars, hash.Length)];
    }
}
