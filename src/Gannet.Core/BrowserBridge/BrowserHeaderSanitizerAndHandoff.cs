using Gannet.Core.Security;

namespace Gannet.Core.BrowserBridge;

/// <summary>
/// Minimal allowlisted header handoff (REQ-BRW-003 / REQ-SEC-007). Secrets go
/// only into the RAM-only, origin-bound store; the returned record is safe to
/// serialize because it structurally cannot contain a cookie value.
/// </summary>
public sealed class BrowserHeaderSanitizerAndHandoff
{
    private const int MaxHeaderChars = 32 * 1024;

    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cookie", "Referer", "User-Agent", "Origin"
    };

    private readonly IEphemeralSessionHeaderStore _store;

    public BrowserHeaderSanitizerAndHandoff(IEphemeralSessionHeaderStore store)
        => _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>The RAM-only store this sanitizer writes to (wiring seam).</summary>
    public IEphemeralSessionHeaderStore Headers => _store;

    public FilteredBrowserHeaders Sanitize(
        Guid downloadId,
        Uri originUri,
        IReadOnlyDictionary<string, string> rawHeaders,
        bool allowSameOriginAuthorization = false)
    {
        ArgumentNullException.ThrowIfNull(originUri);
        ArgumentNullException.ThrowIfNull(rawHeaders);
        if (originUri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Session headers require an http/https origin.", nameof(originUri));

        string? cookie = null, referer = null, userAgent = null, origin = null, authorization = null;
        foreach (var pair in rawHeaders)
        {
            var name = pair.Key ?? string.Empty;
            var isAuthorization = string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase);
            if (!Allowed.Contains(name) && !(isAuthorization && allowSameOriginAuthorization)) continue;
            if (string.IsNullOrEmpty(pair.Value) || pair.Value.Length > MaxHeaderChars) continue;

            var value = Clean(pair.Value);
            if (value.Length == 0) continue;
            if (isAuthorization) authorization = value;
            else if (string.Equals(name, "Cookie", StringComparison.OrdinalIgnoreCase)) cookie = value;
            else if (string.Equals(name, "Referer", StringComparison.OrdinalIgnoreCase)) referer = value;
            else if (string.Equals(name, "User-Agent", StringComparison.OrdinalIgnoreCase)) userAgent = value;
            else if (string.Equals(name, "Origin", StringComparison.OrdinalIgnoreCase)) origin = value;
        }

        if (authorization is not null && !IsSameOrigin(origin, originUri) && !IsSameOrigin(referer, originUri))
            authorization = null;

        EphemeralSecretBuffer? cookieBuffer = null;
        EphemeralSecretBuffer? authBuffer = null;
        try
        {
            if (cookie is not null) cookieBuffer = EphemeralSecretBuffer.FromUtf8Chars(cookie);
            if (authorization is not null) authBuffer = EphemeralSecretBuffer.FromUtf8Chars(authorization);
            if (cookieBuffer is not null || authBuffer is not null)
                _store.SetHeaders(downloadId, originUri, cookieBuffer, authBuffer);
        }
        finally
        {
            cookieBuffer?.Dispose();
            authBuffer?.Dispose();
        }

        return new FilteredBrowserHeaders(referer, userAgent, origin, cookie is not null);
    }

    private static string Clean(string value)
    {
        var chars = value.Where(c => c != '\r' && c != '\n' && c != '\0' && c >= ' ').ToArray();
        return new string(chars).Trim();
    }

    private static bool IsSameOrigin(string? header, Uri originUri)
    {
        if (string.IsNullOrWhiteSpace(header)) return false;
        if (!Uri.TryCreate(header, UriKind.Absolute, out var parsed)) return false;
        return string.Equals(parsed.Scheme, originUri.Scheme, StringComparison.OrdinalIgnoreCase)
               && string.Equals(parsed.Host, originUri.Host, StringComparison.OrdinalIgnoreCase)
               && parsed.Port == originUri.Port;
    }
}
