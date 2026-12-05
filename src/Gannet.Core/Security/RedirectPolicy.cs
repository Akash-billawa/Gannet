namespace Gannet.Core.Security;

public sealed record RedirectDecision(
    bool IsAllowed,
    Uri? NextUri,
    bool StripOriginCredentials,
    string? ErrorCode,
    string? Reason);

/// <summary>
/// WP-1.3 manual redirect validator (REQ-SEC-002, THR-003). Every hop is
/// re-validated with UrlGuard and HTTPS-to-HTTP downgrades are hard-blocked.
/// </summary>
public sealed class RedirectPolicy
{
    private readonly UrlGuard _urlGuard;
    private readonly ResourceLimitsPolicy _limits;
    private readonly UrlValidationContext _redirectContext;

    public RedirectPolicy(UrlGuard? urlGuard = null, ResourceLimitsPolicy? limits = null)
        : this(urlGuard, limits, null) { }

    /// <summary>Test-only seam (Gannet.Core.Tests only); production callers cannot downgrade SSRF protection.</summary>
    internal RedirectPolicy(UrlGuard? urlGuard, ResourceLimitsPolicy? limits, UrlValidationContext? redirectContext)
    {
        _urlGuard = urlGuard ?? new UrlGuard();
        _limits = limits ?? ResourceLimitsPolicy.Default;
        // Production default is ServerRedirect (SSRF-safe). Injectable only so
        // deterministic loopback integration tests can exercise distinct ports.
        _redirectContext = redirectContext ?? new UrlValidationContext(UrlSourceKind.ServerRedirect);
    }

    public RedirectDecision Evaluate(Uri currentUri, string? location, int hopCount, ISet<string>? visited = null)
    {
        ArgumentNullException.ThrowIfNull(currentUri);
        if (string.IsNullOrWhiteSpace(location))
            return new RedirectDecision(false, null, false, "ERR_EMPTY_LOCATION", "Redirect Location is empty.");

        Uri next;
        try { next = new Uri(currentUri, location); }
        catch (UriFormatException)
        {
            return new RedirectDecision(false, null, false, "ERR_INVALID_REDIRECT", "Redirect Location could not be resolved.");
        }

        return Evaluate(currentUri, next, hopCount, visited);
    }

    public RedirectDecision Evaluate(Uri currentUri, Uri nextUri, int hopCount, ISet<string>? visited = null)
    {
        ArgumentNullException.ThrowIfNull(currentUri);
        ArgumentNullException.ThrowIfNull(nextUri);

        if (hopCount > _limits.MaxRedirectHops)
            return new RedirectDecision(false, null, false, "ERR_TOO_MANY_REDIRECTS", $"Redirect limit ({_limits.MaxRedirectHops}) exceeded.");

        var key = Normalize(nextUri);
        if (visited is not null
            && (visited.Contains(key) || visited.Contains(nextUri.AbsoluteUri) || !visited.Add(key)))
            return new RedirectDecision(false, null, false, "ERR_REDIRECT_LOOP", "Redirect loop detected.");

        if (currentUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            && !nextUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return new RedirectDecision(false, null, false, "ERR_HTTPS_DOWNGRADE_BLOCKED", "HTTPS-to-HTTP downgrade is forbidden.");

        var validation = _urlGuard.Validate(nextUri.OriginalString, _redirectContext);
        if (!validation.IsAllowed)
            return new RedirectDecision(false, null, false, validation.ErrorCode ?? "ERR_REDIRECT_BLOCKED", validation.Reason);

        var strip = !OriginKey.FromUri(currentUri).Equals(OriginKey.FromUri(nextUri));
        return new RedirectDecision(true, nextUri, strip, null, null);
    }

    private static string Normalize(Uri uri)
        => $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}:{uri.Port}{uri.AbsolutePath}";
}
