using System.Text.RegularExpressions;
using Gannet.Core.Security;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Redaction for crash reports, logs and breadcrumbs. It builds on the existing
/// WP-1.3 log redactor (headers, URL credentials, query strings, JWT, bearer
/// tokens) and adds the two patterns that matter for a crash report: e-mail
/// addresses and user names embedded in file paths.
/// </summary>
public static partial class CrashRedactor
{
    private static readonly ILogRedactor Base = new LogRedactor();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex AwsKeyRegex();

    [GeneratedRegex(@"\bgh[pousr]_[A-Za-z0-9]{20,}\b",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex GitHubTokenRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9]{20,}\b",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex ApiKeySkRegex();

    [GeneratedRegex(@"(?i)\b(?<key>password|passwd|pwd|secret|token|api_key|apikey|api-key|client_secret|authorization)(?<quote_k>[""']?)(?<sep>\s*[:=]\s*)(?!(?:[""']?)(?:(?:Bearer|Basic)\s+)?\[REDACTED(?:_[A-Z0-9_]+)?\](?:[""']?))(?<val>""[^""\r\n]+""|'[^'\r\n]+'|[^\s,;""'&}\]]+)",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"(?i)\b[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}\b",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?i)(\b[A-Z]:\\Users\\)[^\\\r\n]+",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"(?i)((?:/home/|/Users/))[^/\s]+",
        RegexOptions.CultureInvariant, 250)]
    private static partial Regex UnixUserPathRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        try
        {
            var text = Base.Redact(input);
            text = AwsKeyRegex().Replace(text, "[REDACTED_AWS_KEY]");
            text = GitHubTokenRegex().Replace(text, "[REDACTED_GITHUB_TOKEN]");
            text = ApiKeySkRegex().Replace(text, "[REDACTED_API_KEY]");
            text = KeyValueSecretRegex().Replace(text, "${key}${quote_k}${sep}[REDACTED]");
            text = EmailRegex().Replace(text, "[REDACTED_EMAIL]");
            text = WindowsUserPathRegex().Replace(text, "$1[REDACTED]");
            text = UnixUserPathRegex().Replace(text, "$1[REDACTED]");
            return text;
        }
        catch
        {
            // Redaction must never be the reason a report is lost. If a pattern
            // fails, drop the content rather than write unredacted data.
            return "[unavailable: redaction failed]";
        }
    }

    public static string RedactPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "unavailable";
        return Redact(path);
    }
}
