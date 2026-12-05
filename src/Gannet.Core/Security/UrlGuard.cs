using System.Net;
using System.Net.Sockets;

namespace Gannet.Core.Security;

public enum UrlSourceKind
{
    UserTypedDirect,
    BrowserCaptured,
    ServerRedirect,
    ManifestOrGrabber
}

public readonly record struct UrlValidationContext(UrlSourceKind Source, bool AllowFtp = false);

public sealed record UrlValidationResult(
    bool IsAllowed,
    Uri? NormalizedUri,
    string? ErrorCode,
    string? Reason,
    bool HasEmbeddedUserInfo,
    bool IsUnencryptedProtocol);

/// <summary>
/// WP-1.3 URL parser/validator: strict scheme allowlist, control-char rejection,
/// SSRF address filtering and obfuscated-IP normalization (REQ-SEC-003, THR-004).
/// </summary>
public sealed class UrlGuard
{
    public const int MaxUrlLength = 8192;

    private static readonly (byte[] Network, int Prefix)[] AlwaysBlocked =
    {
        Cidr("169.254.0.0/16"), Cidr("0.0.0.0/8"), Cidr("100.64.0.0/10"),
        Cidr("224.0.0.0/4"), Cidr("255.255.255.255/32"),
        Cidr("fe80::/10"), Cidr("::/128"), Cidr("ff00::/8")
    };

    private static readonly (byte[] Network, int Prefix)[] RestrictedBlocked =
    {
        Cidr("127.0.0.0/8"), Cidr("10.0.0.0/8"), Cidr("172.16.0.0/12"),
        Cidr("192.168.0.0/16"), Cidr("::1/128"), Cidr("fc00::/7")
    };

    private static readonly HashSet<string> ForbiddenSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "smb", "javascript", "data", "blob", "gopher", "ldap", "mailto",
        "ms-msdt", "shell", "res", "about", "chrome", "chrome-extension", "netdoc"
    };

    public UrlValidationResult Validate(string? rawUrl, UrlValidationContext context)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return Deny("ERR_EMPTY_URL", "URL is empty.");
        if (rawUrl.Length > MaxUrlLength) return Deny("ERR_URL_TOO_LONG", "URL exceeds 8192 characters.");
        if (rawUrl.StartsWith("\\\\", StringComparison.Ordinal) || rawUrl.StartsWith("//", StringComparison.Ordinal))
            return Deny("ERR_UNC_PATH", "UNC paths are not allowed.");

        foreach (var c in rawUrl)
            if (c <= 0x1F || c == 0x7F)
                return Deny("ERR_CONTROL_CHARACTER", "URL contains an ASCII control character.");

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            return Deny("ERR_INVALID_URL", "URL could not be parsed.");

        var scheme = uri.Scheme.ToLowerInvariant();
        if (ForbiddenSchemes.Contains(scheme))
            return Deny("ERR_FORBIDDEN_SCHEME", $"Scheme '{scheme}' is not allowed.");

        var ftp = scheme is "ftp" or "ftps";
        if (scheme is not ("http" or "https") && !(ftp && context.AllowFtp))
            return Deny("ERR_FORBIDDEN_SCHEME", $"Scheme '{scheme}' is not allowed in this context.");

        var hasUserInfo = !string.IsNullOrEmpty(uri.UserInfo);
        var host = uri.Host.ToLowerInvariant().Trim('[', ']');

        if (IsForbiddenHostName(host) && context.Source != UrlSourceKind.UserTypedDirect)
            return Deny("ERR_SSRF_BLOCKED", $"Host '{host}' is not allowed for {context.Source}.");

        // IP literals (decimal/hex/octal obfuscation is normalized by Uri + IPAddress.TryParse).
        if (IPAddress.TryParse(host, out var literal))
        {
            var check = ValidateResolvedAddress(literal, context);
            if (!check) return Deny("ERR_SSRF_BLOCKED", $"IP literal '{host}' is not allowed for {context.Source}.");
        }
        else if (context.Source != UrlSourceKind.UserTypedDirect && LooksLikeObfuscatedIp(host))
        {
            return Deny("ERR_SSRF_BLOCKED", "Obfuscated IP literal is not allowed.");
        }

        return new UrlValidationResult(true, uri, null, null, hasUserInfo, ftp || scheme == "http");
    }

    public bool IsAllowed(string? rawUrl, UrlValidationContext context) => Validate(rawUrl, context).IsAllowed;

    /// <summary>
    /// Validates a DNS-resolved address before a socket is opened (DNS-rebinding guard).
    /// IPv4-mapped IPv6 is unwrapped first so ::ffff:127.0.0.1 cannot bypass IPv4 rules.
    /// </summary>
    public bool ValidateResolvedAddress(IPAddress address, UrlValidationContext context)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        foreach (var cidr in AlwaysBlocked)
            if (Matches(address, cidr)) return false;
        if (context.Source == UrlSourceKind.UserTypedDirect) return true;
        foreach (var cidr in RestrictedBlocked)
            if (Matches(address, cidr)) return false;
        return true;
    }

    private static bool IsForbiddenHostName(string host)
    {
        if (host == "localhost" || host == "ip6-localhost") return true;
        if (host.EndsWith(".localhost", StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool LooksLikeObfuscatedIp(string host)
    {
        if (host.Length == 0) return false;
        if (host.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return true;
        var allDigits = true;
        foreach (var c in host) if (!char.IsAsciiDigit(c)) { allDigits = false; break; }
        return allDigits;
    }

    private static UrlValidationResult Deny(string code, string reason)
        => new(false, null, code, reason, false, false);

    private static (byte[], int) Cidr(string value)
    {
        var parts = value.Split('/');
        return (IPAddress.Parse(parts[0]).GetAddressBytes(), int.Parse(parts[1]));
    }

    private static bool Matches(IPAddress address, (byte[] Network, int Prefix) cidr)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != cidr.Network.Length) return false;
        var whole = cidr.Prefix / 8;
        var remainder = cidr.Prefix % 8;
        for (var i = 0; i < whole; i++)
            if (bytes[i] != cidr.Network[i]) return false;
        if (remainder > 0)
        {
            var mask = (byte)(0xFF << (8 - remainder));
            if ((bytes[whole] & mask) != (cidr.Network[whole] & mask)) return false;
        }
        return true;
    }
}
