using System.Text.RegularExpressions;

namespace Gannet.Core.Models;

/// <summary>
/// Defines a per-server connection limit exception matching IDM's Options -> Connection table:
/// Server pattern (e.g. "*.example.com", "ftp.mirror.org"), protocol ("ANY", "HTTP", "HTTPS", "FTP"),
/// and maximum concurrent connection count (1, 2, 4, 8, 16, 24, 32).
/// </summary>
public sealed class ServerConnectionException
{
    public string ServerPattern { get; set; } = string.Empty;
    public string Protocol { get; set; } = "ANY";
    public int MaxConnections { get; set; } = 2;

    public bool Matches(string urlText)
    {
        if (string.IsNullOrWhiteSpace(urlText)) return false;
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri)) return false;

        return Matches(uri.Scheme, uri.Host);
    }

    public bool Matches(string scheme, string host)
    {
        if (!MatchesProtocol(scheme)) return false;
        return MatchesHost(host);
    }

    public bool MatchesProtocol(string scheme)
    {
        if (string.IsNullOrWhiteSpace(Protocol) ||
            string.Equals(Protocol, "ANY", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Protocol, "*", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(Protocol, scheme, StringComparison.OrdinalIgnoreCase);
    }

    public bool MatchesHost(string host)
    {
        if (string.IsNullOrWhiteSpace(ServerPattern)) return false;
        var pattern = ServerPattern.Trim();
        var targetHost = host.Trim();

        if (pattern == "*") return true;

        if (string.Equals(pattern, targetHost, StringComparison.OrdinalIgnoreCase))
            return true;

        if (pattern.StartsWith("*."))
        {
            var baseDomain = pattern[2..];
            if (string.Equals(baseDomain, targetHost, StringComparison.OrdinalIgnoreCase))
                return true;
            if (targetHost.EndsWith("." + baseDomain, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        if (!pattern.Contains('*') && targetHost.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (pattern.Contains('*') || pattern.Contains('?'))
        {
            try
            {
                var regexPattern = "^" + Regex.Escape(pattern)
                    .Replace("\\*", ".*")
                    .Replace("\\?", ".") + "$";
                return Regex.IsMatch(targetHost, regexPattern, RegexOptions.IgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }
}
