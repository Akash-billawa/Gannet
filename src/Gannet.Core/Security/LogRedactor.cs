using System.Text.RegularExpressions;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.3 mandatory redaction pipeline (REQ-SEC-011). All patterns are compiled
/// with a 250 ms match timeout so pathological inputs cannot cause ReDoS.
/// </summary>
public interface ILogRedactor
{
    string Redact(string? input);
    string RedactUri(Uri? uri);
}

public sealed partial class LogRedactor : ILogRedactor
{
    [GeneratedRegex(@"(?im)(?<name>(?:Proxy-Authorization|Authorization|Set-Cookie|Cookie|X-Api-Key|X-Auth-Token))\s*:\s*.*$",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex HeaderRegex();

    [GeneratedRegex(@"(?<scheme>https?://)(?<user>[^:/@\s]+):(?<secret>[^@\s/]+)@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex UserInfoRegex();

    [GeneratedRegex(@"(?i)(?<lead>[?&])(?<key>access_token|refresh_token|id_token|api_key|apikey|x-amz-signature|x-amz-security-token|x-amz-credential|sessionid|password|passwd|signature|secret|session|token|auth|key|sig|pwd|sid|jwt|sas)=[^&\s]*",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex QueryRegex();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)\b(?<kind>Bearer|Basic)\s+[A-Za-z0-9+/=._~-]{4,}",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex SchemeTokenRegex();

    public string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var text = JwtRegex().Replace(input, "[REDACTED_JWT]");
        text = HeaderRegex().Replace(text, "${name}: [REDACTED]");
        text = UserInfoRegex().Replace(text, "${scheme}[REDACTED]@");
        text = QueryRegex().Replace(text, "${lead}${key}=[REDACTED]");
        text = SchemeTokenRegex().Replace(text, "${kind} [REDACTED]");
        return text;
    }

    public string RedactUri(Uri? uri)
        => uri is null ? string.Empty : Redact(uri.GetComponents(UriComponents.AbsoluteUri, UriFormat.Unescaped));
}
