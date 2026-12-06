using System;
using System.Linq;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1 / R7): reason strings are sanitized at registration — no
// passkey, tracker query, rpc-secret or raw magnet in resolver journals.
public static class ContributorReasonSanitizer
{
    public static string Sanitize(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        var s = reason;
        var q = s.IndexOf('?');
        if (q >= 0) s = s[..q];
        foreach (var marker in new[] { "passkey", "rpc-secret", "magnet:?" })
            if (s.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                s = "<redacted>";
        // Reduce a URL to scheme://host:port.
        if (s.Contains("://", StringComparison.Ordinal))
        {
            try { var u = new Uri(s); s = $"{u.Scheme}://{u.Host}:{u.Port}"; }
            catch { s = "<redacted>"; }
        }
        return new string(s.Take(200).ToArray());
    }
}
