using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Security;

namespace Gannet.Core.SiteGrabber;

public sealed class GrabberScopeGuard
{
    private readonly UrlGuard _guard;
    private readonly UrlValidationContext _context;
    private readonly ISafeFileGuard _fileGuard;
    private readonly FilenameSanitizer _sanitizer = new();

    public GrabberScopeGuard(UrlGuard? guard = null, ISafeFileGuard? fileGuard = null)
        : this(guard, fileGuard, null) { }

    internal GrabberScopeGuard(UrlGuard? guard, ISafeFileGuard? fileGuard, UrlValidationContext? context)
    {
        _guard = guard ?? new UrlGuard();
        _fileGuard = fileGuard ?? new SafeFileGuard();
        _context = context ?? new UrlValidationContext(UrlSourceKind.ManifestOrGrabber);
    }

    public GrabberSkipReason Validate(Uri seedUri, Uri candidate, GrabberScopeOptions scope,
        RobotsRuleset? robots, GrabberFilterOptions? filter)
    {
        var check = _guard.Validate(candidate.ToString(), _context);
        if (!check.IsAllowed || check.NormalizedUri is null)
        {
            var scheme = candidate.Scheme;
            return scheme.Equals("file", StringComparison.OrdinalIgnoreCase)
                   || scheme.Equals("javascript", StringComparison.OrdinalIgnoreCase)
                   || scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
                ? GrabberSkipReason.SsrfOrSchemeBlocked
                : GrabberSkipReason.SsrfOrSchemeBlocked;
        }
        if (seedUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            && !candidate.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return GrabberSkipReason.HttpsDowngradeBlocked;

        var host = candidate.Host.ToLowerInvariant();
        var seedHost = seedUri.Host.ToLowerInvariant();
        if (!host.Equals(seedHost, StringComparison.Ordinal)
            && !(scope.DomainScope == DomainScopeMode.IncludeSubdomains && host.EndsWith("." + seedHost, StringComparison.Ordinal)))
            return GrabberSkipReason.OutOfDomainScope;

        if (!string.IsNullOrWhiteSpace(scope.PathPrefix)
            && !candidate.AbsolutePath.StartsWith(scope.PathPrefix, StringComparison.OrdinalIgnoreCase))
            return GrabberSkipReason.OutOfPathScope;

        if (scope.RespectRobotsTxt && robots is not null && !robots.IsAllowed(candidate))
            return GrabberSkipReason.BlockedByRobotsTxt;

        if (filter is not null && !filter.Matches(candidate)) return GrabberSkipReason.Filtered;
        return GrabberSkipReason.None;
    }

    public string BuildSafeRelativePath(Uri fileUri, string destinationRoot)
    {
        var root = Path.GetFullPath(destinationRoot);
        var decoded = Uri.UnescapeDataString(fileUri.AbsolutePath);
        var segments = decoded.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s != "." && s != "..").ToArray();
        var clean = segments.Select(s => _sanitizer.Sanitize(s).SafeFileName).Where(s => s.Length > 0).ToArray();
        if (clean.Length == 0) clean = new[] { "download" };

        var relative = string.Join(Path.DirectorySeparatorChar, clean);
        while (relative.Length > 180 && clean.Length > 1)
        {
            clean = clean[1..];
            relative = string.Join(Path.DirectorySeparatorChar, clean);
        }
        var full = Path.Combine(root, relative);
        _fileGuard.ValidatePathWithinRoot(root, full);

        if (!File.Exists(full)) return relative;
        var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fileUri.AbsoluteUri)))[..8].ToLowerInvariant();
        var directory = Path.GetDirectoryName(full)!;
        var fileName = Path.GetFileNameWithoutExtension(clean[^1]) + "-" + suffix + Path.GetExtension(clean[^1]);
        var alternative = Path.Combine(directory, fileName);
        _fileGuard.ValidatePathWithinRoot(root, alternative);
        return Path.GetRelativePath(root, alternative);
    }
}
