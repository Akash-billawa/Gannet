using System;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Gannet.Core.Models;

/// <summary>
/// Saved site login credentials for HTTP Basic / Digest authentication.
/// Matches against download URLs by host pattern, wildcards, or path prefixes.
/// </summary>
public sealed class SavedLogin
{
    private string _password = string.Empty;

    public string HostPattern { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// The plaintext password. Reading returns the usable secret; assigning stores it
    /// protected, so the in-memory field never holds a long-lived plaintext copy.
    /// </summary>
    [JsonIgnore]
    public string Password
    {
        get => _password;
        set => _password = value ?? string.Empty;
    }

    /// <summary>
    /// Serialized form of <see cref="Password"/>. Always DPAPI-protected, and a legacy
    /// plaintext value from an older settings file is protected on read so the next save
    /// writes ciphertext without a separate migration step.
    /// </summary>
    [JsonPropertyName("Password")]
    public string ProtectedPassword
    {
        get => SecretProtector.Protect(_password);
        set => _password = SecretProtector.Unprotect(value);
    }

    /// <summary>
    /// Checks if this saved login matches the given download URL.
    /// Supports:
    /// - Exact host match: "httpbin.org" matches "https://httpbin.org/..."
    /// - Scheme-prefixed: "https://httpbin.org" matches "https://httpbin.org/..."
    /// - Wildcards: "*.example.com", "*example*", or "*"
    /// - Path prefixes: "httpbin.org/basic-auth" matches URLs starting with that path
    /// - Port matching: "localhost:8080" matches only port 8080
    /// </summary>
    public bool Matches(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(HostPattern)) return false;
        var rawPattern = HostPattern.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        // Normalize pattern: strip protocol prefix if any (e.g. http:// or https://)
        var pattern = rawPattern;
        if (pattern.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) pattern = pattern.Substring(8);
        else if (pattern.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) pattern = pattern.Substring(7);
        else if (pattern.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) pattern = pattern.Substring(6);

        // If pattern contains a path (e.g. "httpbin.org/basic-auth"):
        var slashIdx = pattern.IndexOf('/');
        string patternHost;
        string? patternPath = null;
        if (slashIdx >= 0)
        {
            patternHost = pattern.Substring(0, slashIdx).Trim();
            patternPath = pattern.Substring(slashIdx).TrimEnd('/');
        }
        else
        {
            patternHost = pattern.Trim();
        }

        // Strip port from patternHost if present and not a wildcard
        if (patternHost.Contains(':') && !patternHost.Contains('*'))
        {
            var colon = patternHost.IndexOf(':');
            if (int.TryParse(patternHost.Substring(colon + 1), out var port))
            {
                if (uri.Port != port) return false;
                patternHost = patternHost.Substring(0, colon);
            }
        }

        var urlHost = uri.Host;
        bool hostMatches;

        if (patternHost.Equals("*", StringComparison.OrdinalIgnoreCase))
        {
            hostMatches = true;
        }
        else if (patternHost.StartsWith("*.") && patternHost.Length > 2)
        {
            var suffix = patternHost.Substring(2);
            hostMatches = urlHost.Equals(suffix, StringComparison.OrdinalIgnoreCase) ||
                          urlHost.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase);
        }
        else if (patternHost.Contains('*'))
        {
            var regexPattern = "^" + Regex.Escape(patternHost).Replace("\\*", ".*") + "$";
            hostMatches = Regex.IsMatch(urlHost, regexPattern, RegexOptions.IgnoreCase);
        }
        else
        {
            hostMatches = urlHost.Equals(patternHost, StringComparison.OrdinalIgnoreCase) ||
                          urlHost.EndsWith("." + patternHost, StringComparison.OrdinalIgnoreCase);
        }

        if (!hostMatches) return false;

        if (!string.IsNullOrEmpty(patternPath))
        {
            var urlPath = uri.AbsolutePath.TrimEnd('/');
            return urlPath.StartsWith(patternPath, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }
}
