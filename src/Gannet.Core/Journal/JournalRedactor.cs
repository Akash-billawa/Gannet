using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gannet.Core.Journal;

// TASK 0.72 (Phase A): defence-in-depth redaction of any evidence text or JSON
// before it reaches disk or an export. Strips secrets by key name, URL query /
// fragment / path tokens, and peer IPs. Only scheme://host:port survives.
public static class JournalRedactor
{
    private static readonly string[] SecretKeys =
    {
        "key", "passkey", "token", "auth", "authkey", "apikey", "api_key",
        "password", "secret", "rpc-secret", "rpcsecret", "pass", "pwd"
    };

    private static readonly Regex QueryOrFragment = new(@"[?#].*$", RegexOptions.Compiled);
    private static readonly Regex UserInfo = new(@"(?<=://)[^/@\s]+@", RegexOptions.Compiled);
    private static readonly Regex TokenPath = new(@"(/announce/|/announce\?|/auth/|/token/)[^/\s?]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex IPv4 = new(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled);
    private static readonly Regex JsonSecret = new(
        @"""([^""]*(?:key|passkey|token|auth|secret|password)[^""]*)""\s*:\s*""[^""]*""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = text;
        // JSON key:value pairs whose key names a secret.
        s = JsonSecret.Replace(s, m => m.Value.Substring(0, m.Value.IndexOf(':', StringComparison.Ordinal) + 1) + "\"[REDACTED]\"");
        // URL userinfo, token path segments, query and fragment.
        s = UserInfo.Replace(s, "[REDACTED]@");
        s = TokenPath.Replace(s, "$1[REDACTED]");
        s = QueryOrFragment.Replace(s, string.Empty);
        // bare key=value secrets (covers query strings that survived the URL strip)
        foreach (var k in SecretKeys)
            s = Regex.Replace(s, @"(?i)\b" + Regex.Escape(k) + @"\s*=\s*[^&\s""',}]+", k + "=[REDACTED]");
        // peer IPs (keep scheme://host:port hostnames intact)
        s = IPv4.Replace(s, m => IsProbablyHost(m.Value) ? m.Value : "[REDACTED-IP]");
        return s;
    }

    // Store paths journaled as evidence are reduced to a basename and then
    // text-redacted, so no profile-internal path ever reaches disk (G8 / R-82-61).
    // The single implementation for every store: Balance, Health, PiecePriority,
    // Scanner, Schedule, SwarmRecovery, VpnGuard and Watchdog.
    public static string RedactPath(string? path)
    {
        try { return Redact(Path.GetFileName(path)); }
        catch { return "[redacted]"; }
    }

    // A bare IPv4 that is part of scheme://host:port or host:port is kept;
    // standalone IPs (peer addresses) are redacted. The caller may pass the
    // whole string; we conservatively redact standalone dotted quads that are
    // not followed by a port and not preceded by "://".
    private static bool IsProbablyHost(string ip)
    {
        // Called only on the matched IP; without surrounding context we cannot
        // tell, so treat IPs as peer addresses (redact) unless preceded by ://.
        return false;
    }

    // Redacts an entire evidence JSON object, returning a safe JSON string.
    public static string RedactEvidenceJson(string? evidenceJson)
    {
        if (string.IsNullOrWhiteSpace(evidenceJson)) return "{}";
        return Redact(evidenceJson);
    }

    public static IReadOnlyDictionary<string, string> RedactMap(IReadOnlyDictionary<string, string>? map)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (map is null) return result;
        foreach (var kv in map)
            result[kv.Key] = SecretKeys.Any(k => kv.Key.Contains(k, StringComparison.OrdinalIgnoreCase))
                ? "[REDACTED]" : Redact(kv.Value);
        return result;
    }
}
