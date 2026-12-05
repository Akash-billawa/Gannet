using System;
using System.Collections.Generic;
using System.Text;

namespace Gannet.Core.Models;

/// <summary>
/// Tracker-credential hygiene for URLs (D-027).
///
/// A magnet URI or a tracker URL can carry a per-user credential in the query
/// string (<c>?passkey=...</c>, <c>?authkey=...</c>, ...). Gannet must keep using
/// that credential at runtime - the tracker rejects anonymous announces - while
/// never writing it to disk in the clear.
///
/// Mechanism: the credential value is encrypted with the existing
/// <see cref="SecretProtector"/> (Windows DPAPI, <c>DataProtectionScope.CurrentUser</c>)
/// and stored URL-encoded inside the same query parameter, so the parameter
/// name, the parameter order and the rest of the URL stay byte-identical. The
/// engine receives the decrypted URL in memory only; the persisted form carries
/// ciphertext.
///
/// Scope choice: DPAPI <c>CurrentUser</c> is correct for this application - the
/// store lives in the user's own <c>%LOCALAPPDATA%\Gannet</c> profile and the
/// product runs as the interactive user. A store copied to another Windows
/// account cannot decrypt the credential (it degrades to an unauthenticated
/// announce instead of leaking), and no key material is stored next to the data.
///
/// Boundaries (documented, not silently changed):
/// - Only query-string credentials are protected. A credential embedded in the
///   path (<c>/announce/ABCDEF</c>) cannot be told apart from an ordinary path
///   segment without breaking real trackers, so it is left as-is.
/// - The encrypted form of the credential is still stored in the URL; it is
///   useless outside the user's Windows account.
/// - The editable URL field and the row properties dialog show the URL the
///   user entered (an input surface, not a summary). Every persisted, exported,
///   logged and summarised surface is redacted.
/// </summary>
public static class TrackerSecret
{
    /// <summary>Replacement shown in redacted output.</summary>
    public const string Redacted = "***";

    /// <summary>
    /// Query parameters whose value is treated as a tracker credential.
    /// Comparison is case-insensitive on the decoded parameter name.
    /// </summary>
    public static readonly IReadOnlyList<string> SecretParameters = new[]
    {
        "passkey", "authkey", "apikey", "api_key", "token", "access_token",
        "secret", "secret_key", "password", "passwd", "pd_key", "auth", "key"
    };

    /// <summary>True when the parameter name is a known credential parameter.</summary>
    public static bool IsSecretParameter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var decoded = SafeUnescape(name).Trim().ToLowerInvariant();
        foreach (var candidate in SecretParameters)
        {
            if (string.Equals(decoded, candidate, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private const int MaxNestedDepth = 3;

    // A credential embedded in a URL path (e.g. /announce/<passkey> as used by
    // several private trackers) looks like a single long, high-entropy
    // segment. Detect it conservatively: >= 24 chars, URL-safe charset only,
    // at least one letter and one digit, and not the shape of a v1/v2 infohash.
    private static bool IsCredentialSegment(string seg)
    {
        if (seg.Length < 24) return false;
        // Strip a short trailing extension (.torrent, .bin, .pieces...)
        // before the infohash check: the descriptor family is 40/64 hex
        // plus an extension, never a passkey.
        var dot = seg.LastIndexOf('.');
        var stem = (dot > 0 && seg.Length - dot <= 9) ? seg[..dot] : seg;
        var stemHex = IsAllHex(stem);
        var hex = true;
        var hasDigit = false;
        var hasLetter = false;
        foreach (var c in seg)
        {
            if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) return false;
            if (char.IsDigit(c)) hasDigit = true; else hasLetter = true;
            if (!Uri.IsHexDigit(c)) hex = false;
        }
        // 40- or 64-char hex is the infohash shape, never a passkey.
        if (stemHex && (stem.Length == 40 || stem.Length == 64)) return false;
        if (hex && (seg.Length == 40 || seg.Length == 64)) return false;
        return hasDigit && hasLetter;
    }

    private static bool IsAllHex(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
        {
            if (!Uri.IsHexDigit(c)) return false;
        }
        return true;
    }

    // A passkey only matters inside a tracker-style announce/scrape path.
    // Restricting the path heuristic to those contexts keeps innocent
    // high-entropy-looking strings (temp dirs, descriptor paths) intact
    // and still catches /announce/<passkey> and <passkey>/announce.
    private static bool IsTrackerContextSegment(string seg)
    {
        var d = SafeUnescape(seg).Trim().ToLowerInvariant();
        if (d.Length == 0) return false;
        return d.StartsWith("announce", StringComparison.Ordinal)
            || d.StartsWith("scrape", StringComparison.Ordinal)
            || d.StartsWith("tracker", StringComparison.Ordinal)
            || d.StartsWith("torrent", StringComparison.Ordinal);
    }

    private static bool HasTrackerContext(IReadOnlyList<string> segments)
    {
        foreach (var seg in segments)
        {
            if (IsTrackerContextSegment(seg)) return true;
        }
        return false;
    }

    // True when the segment is secret-shaped: either an already-protected
    // DPAPI value, or a credential-looking high-entropy segment.
    private static bool IsSecretSegment(string seg)
    {
        var decoded = SafeUnescape(seg);
        if (decoded.Length == 0) return false;
        return SecretProtector.IsProtected(decoded) || IsCredentialSegment(decoded);
    }

    // Splits a URL into scheme+authority prefix, path segments, query part
    // and fragment. Returns false for URLs with no credential-relevant path.
    private static bool TrySplitPath(string url, out string prefix, out List<string> segments, out string rest)
    {
        prefix = string.Empty;
        segments = new List<string>();
        rest = string.Empty;
        var qi = url.IndexOf('?');
        var pathPart = qi >= 0 ? url[..qi] : url;
        rest = qi >= 0 ? url[qi..] : string.Empty;

        var schemeEnd = pathPart.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            var hostStart = schemeEnd + 3;
            var firstSlash = pathPart.IndexOf('/', hostStart);
            if (firstSlash < 0) { prefix = pathPart; return false; }
            prefix = pathPart[..firstSlash];
            pathPart = pathPart[firstSlash..];
        }

        if (pathPart.Length <= 1) return false;
        foreach (var seg in pathPart.Split('/'))
        {
            segments.Add(seg);
        }
        return true;
    }

    private static string RebuildPath(string prefix, IReadOnlyList<string> segments, string rest)
    {
        var path = string.Join('/', segments);
        return prefix + path + rest;
    }

    // Transforms path segments that carry a credential (DPAPI-mask them or
    // hide them entirely, depending on the operation). Idempotent for
    // already-protected segments.
    private static string TransformPathSegments(string url, bool protect, bool redact, ref bool hadFailure)
    {
        if (!TrySplitPath(url, out var prefix, out var segments, out var rest)) return url;
        if (!HasTrackerContext(segments)) return url;
        var changed = false;
        for (var i = 0; i < segments.Count; i++)
        {
            var raw = segments[i];
            if (raw.Length == 0 || IsTrackerContextSegment(raw)) continue;
            var decoded = SafeUnescape(raw);
            if (decoded.Length == 0) continue;
            if (SecretProtector.IsProtected(decoded))
            {
                if (redact)
                {
                    segments[i] = "***";
                    changed = true;
                    continue;
                }
                if (protect) continue; // already protected: leave untouched
                // unprotect
                var plain = SecretProtector.Unprotect(decoded);
                if (plain.Length == 0)
                {
                    hadFailure = true;
                    segments[i] = "dpapi-redacted";
                    changed = true;
                    continue;
                }
                segments[i] = Uri.EscapeDataString(plain);
                changed = true;
                continue;
            }
            if (!IsCredentialSegment(decoded)) continue;
            if (redact)
            {
                segments[i] = "***";
                changed = true;
                continue;
            }
            var cipher = SecretProtector.Protect(decoded);
            if (string.Equals(cipher, decoded, StringComparison.Ordinal)) continue; // no DPAPI on this host
            segments[i] = Uri.EscapeDataString(cipher);
            changed = true;
        }
        if (!changed) return url;
        return RebuildPath(prefix, segments, rest);
    }

    /// <summary>
    /// Encrypts every credential parameter value in the URL. Already-protected
    /// values are left untouched, so the operation is idempotent.
    /// </summary>
    public static string ProtectUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url ?? string.Empty;
        var failed = false;
        return Transform(url, protect: true, redact: false, ref failed);
    }

    /// <summary>
    /// Decrypts every credential parameter value in the URL. A value that
    /// cannot be decrypted (for example a store written by another Windows
    /// account) degrades to an empty credential rather than to a broken blob,
    /// and <paramref name="hadFailure"/> reports it.
    /// </summary>
    public static string UnprotectUrl(string? url, out bool hadFailure)
    {
        hadFailure = false;
        if (string.IsNullOrEmpty(url)) return url ?? string.Empty;
        return Transform(url, protect: false, redact: false, hadFailure: ref hadFailure);
    }

    /// <summary>Decrypts every credential parameter value in the URL.</summary>
    public static string UnprotectUrl(string? url) => UnprotectUrl(url, out _);

    /// <summary>
    /// Replaces every credential parameter value with <see cref="Redacted"/>.
    /// Used for exports, logs, diagnostics and summaries.
    /// </summary>
    public static string RedactUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url ?? string.Empty;
        var failed = false;
        return Transform(url, protect: false, redact: true, ref failed);
    }

    /// <summary>
    /// True when the URL carries a credential parameter whose value is still
    /// plaintext (i.e. a legacy value written by an older build).
    /// </summary>
    public static bool ContainsPlaintextSecret(string? url) => ContainsPlaintextSecret(url, 0);

    private static bool ContainsPlaintextSecretInPath(string url)
    {
        if (!TrySplitPath(url, out _, out var segments, out _)) return false;
        if (!HasTrackerContext(segments)) return false;
        foreach (var seg in segments)
        {
            if (seg.Length == 0 || IsTrackerContextSegment(seg)) continue;
            var decoded = SafeUnescape(seg);
            if (decoded.Length == 0) continue;
            if (SecretProtector.IsProtected(decoded)) continue;
            if (IsCredentialSegment(decoded)) return true;
        }
        return false;
    }

    private static bool ContainsPlaintextSecret(string? url, int depth)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (ContainsPlaintextSecretInPath(url)) return true;
        foreach (var (name, value) in QueryParts(url))
        {
            if (string.IsNullOrEmpty(value)) continue;
            var decoded = SafeUnescape(value);
            if (decoded.Length == 0) continue;
            if (!IsSecretParameter(name))
            {
                if (depth < MaxNestedDepth && decoded.Contains("://", StringComparison.Ordinal)
                    && ContainsPlaintextSecret(decoded, depth + 1))
                {
                    return true;
                }
                continue;
            }
            if (SecretProtector.IsProtected(decoded)) continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// True when the URL carries a credential parameter at all (plaintext or
    /// protected). Used to decide whether a URL needs protecting or redacting.
    /// </summary>
    public static bool HasSecretParameter(string? url) => HasSecretParameter(url, 0);

    private static bool HasSecretParameterInPath(string url)
    {
        if (!TrySplitPath(url, out _, out var segments, out _)) return false;
        if (!HasTrackerContext(segments)) return false;
        foreach (var seg in segments)
        {
            if (IsTrackerContextSegment(seg)) continue;
            if (IsSecretSegment(seg)) return true;
        }
        return false;
    }

    private static bool HasSecretParameter(string? url, int depth)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (HasSecretParameterInPath(url)) return true;
        foreach (var (name, value) in QueryParts(url))
        {
            if (string.IsNullOrEmpty(value)) continue;
            if (IsSecretParameter(name)) return true;
            if (depth >= MaxNestedDepth) continue;
            var decoded = SafeUnescape(value);
            if (decoded.Contains("://", StringComparison.Ordinal) && HasSecretParameter(decoded, depth + 1)) return true;
        }
        return false;
    }

    /// <summary>
    /// Removes credential-bearing parameters (and any nested URL parameter
    /// whose target carries a credential) from the query string. Used when a
    /// magnet is submitted to the engine for a payload job: the metadata
    /// itself carries the announce list, so dropping the tracker parameters
    /// changes nothing for the swarm, and the magnet never reaches the
    /// engine's session file with a credential.
    /// </summary>
    public static string RemoveSecretParameters(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url ?? string.Empty;
        // Drop credential-shaped path segments entirely (the payload job
        // announces via the metadata's own announce list, so the tracker
        // parameter must never reach the engine's session file).
        string stripped;
        if (TrySplitPath(url, out var prefix, out var pathSegments, out var rest))
        {
            var kept = new List<string>(pathSegments.Count);
            var changed = false;
            if (HasTrackerContext(pathSegments))
            {
                foreach (var seg in pathSegments)
                {
                    if (seg.Length == 0 || IsTrackerContextSegment(seg)) { kept.Add(seg); continue; }
                    if (IsSecretSegment(seg)) { changed = true; continue; }
                    kept.Add(seg);
                }
            }
            else
            {
                kept.AddRange(pathSegments);
            }
            stripped = changed ? RebuildPath(prefix, kept, rest) : url;
        }
        else
        {
            stripped = url;
        }

        var parts = QueryParts(stripped);
        if (parts.Count == 0) return stripped;

        var keptQuery = new List<(string Name, string Value)>(parts.Count);
        var changedQuery = false;
        foreach (var (name, value) in parts)
        {
            if (string.IsNullOrEmpty(value)) { keptQuery.Add((name, value)); continue; }

            var decoded = SafeUnescape(value);
            if (IsSecretParameter(name) || HasNestedCredential(decoded, 0))
            {
                // Credential-bearing parameter: drop it (and its value).
                changedQuery = true;
                continue;
            }
            keptQuery.Add((name, value));
        }
        if (!changedQuery) return stripped;
        return Rebuild(stripped, keptQuery);

        static bool HasNestedCredential(string? decoded, int depth)
        {
            if (depth >= MaxNestedDepth || string.IsNullOrEmpty(decoded)) return false;
            if (!decoded.Contains("://", StringComparison.Ordinal)) return false;
            return ContainsPlaintextSecret(decoded, depth + 1);
        }
    }

    private static string Transform(string url, bool protect, bool redact, ref bool hadFailure, int depth = 0)
    {
        // Step 0: credentials embedded as path segments (e.g. /announce/<key>).
        url = TransformPathSegments(url, protect, redact, ref hadFailure);

        var parts = QueryParts(url);
        if (parts.Count == 0) return url;

        var changed = false;
        for (var i = 0; i < parts.Count; i++)
        {
            var (name, value) = parts[i];
            if (string.IsNullOrEmpty(value)) continue;

            var decoded = SafeUnescape(value);
            if (decoded.Length == 0) continue;

            // A magnet carries its tracker as the value of tr=, so the
            // credential usually lives one level down inside that value.
            if (!IsSecretParameter(name) && depth < MaxNestedDepth && decoded.Contains("://", StringComparison.Ordinal))
            {
                var nested = Transform(decoded, protect, redact, ref hadFailure, depth + 1);
                if (!string.Equals(nested, decoded, StringComparison.Ordinal))
                {
                    parts[i] = (name, Uri.EscapeDataString(nested));
                    changed = true;
                }
                continue;
            }

            if (!IsSecretParameter(name)) continue;

            if (redact)
            {
                parts[i] = (name, Uri.EscapeDataString(Redacted));
                changed = true;
                continue;
            }

            if (protect)
            {
                if (SecretProtector.IsProtected(decoded)) continue; // idempotent
                var cipher = SecretProtector.Protect(decoded);
                if (string.Equals(cipher, decoded, StringComparison.Ordinal))
                {
                    // No protection available on this platform: keep the value
                    // as-is rather than dropping the credential.
                    continue;
                }
                parts[i] = (name, Uri.EscapeDataString(cipher));
                changed = true;
                continue;
            }

            // unprotect
            if (!SecretProtector.IsProtected(decoded)) continue; // legacy plaintext, nothing to do
            var plain = SecretProtector.Unprotect(decoded);
            if (string.IsNullOrEmpty(plain))
            {
                hadFailure = true;
                parts[i] = (name, string.Empty);
                changed = true;
                continue;
            }
            parts[i] = (name, Uri.EscapeDataString(plain));
            changed = true;
        }

        if (!changed) return url;
        return Rebuild(url, parts);
    }

    private static string Rebuild(string url, List<(string Name, string Value)> parts)
    {
        var q = url.IndexOf('?');
        if (q < 0) return url;
        var prefix = url[..(q + 1)];
        var rest = url[(q + 1)..];
        var fragment = string.Empty;
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = rest[hash..];
            rest = rest[..hash];
        }
        var sb = new StringBuilder(prefix);
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) sb.Append('&');
            sb.Append(parts[i].Name);
            if (parts[i].Value.Length > 0)
            {
                sb.Append('=');
                sb.Append(parts[i].Value);
            }
        }
        sb.Append(fragment);
        return sb.ToString();
    }

    private static List<(string Name, string Value)> QueryParts(string url)
    {
        var result = new List<(string, string)>();
        var q = url.IndexOf('?');
        if (q < 0) return result;
        var query = url[(q + 1)..];
        var hash = query.IndexOf('#');
        if (hash >= 0) query = query[..hash];
        if (query.Length == 0) return result;
        foreach (var segment in query.Split('&'))
        {
            if (segment.Length == 0) continue;
            var eq = segment.IndexOf('=');
            if (eq < 0)
            {
                result.Add((segment, string.Empty));
                continue;
            }
            result.Add((segment[..eq], segment[(eq + 1)..]));
        }
        return result;
    }

    private static string SafeUnescape(string value)
    {
        try { return Uri.UnescapeDataString(value); }
        catch (UriFormatException) { return value; }
    }
}
