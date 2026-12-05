using Gannet.Core.Security;

namespace Gannet.Core.SiteGrabber;

public enum DomainScopeMode { ExactHostOnly, IncludeSubdomains }
public enum ExtractedLinkKind { PageOrFile, Asset }
public enum RobotsFetchOutcome { Disabled, Loaded, NotFoundAllowAll, UnavailableFailClosed }
public enum GrabberSkipReason
{
    None, OutOfDomainScope, OutOfPathScope, BlockedByRobotsTxt,
    HttpsDowngradeBlocked, SsrfOrSchemeBlocked, Filtered, DepthCap, FileCap
}
public enum GrabberFileOutcomeKind { Completed, Failed, SkippedByBudget, Canceled }

public sealed record GrabberScopeOptions(
    int MaxDepth = 2,
    int MaxFiles = 100,
    double MaxRequestsPerSecond = 4.0,
    int MaxHtmlPagesToVisit = 200,
    int MaxHtmlPageBytes = 4_194_304,
    int MaxRobotsTxtBytes = 524_288,
    DomainScopeMode DomainScope = DomainScopeMode.ExactHostOnly,
    string? PathPrefix = null,
    bool RespectRobotsTxt = true,
    long? MaxTotalBytes = null)
{
    public const int MaxRobotsCrawlDelaySeconds = 30;

    public GrabberScopeOptions Normalize(ResourceLimitsPolicy? limits = null)
    {
        limits ??= ResourceLimitsPolicy.Default;
        var depth = Math.Clamp(MaxDepth, 0, limits.MaxGrabberDepth);
        var files = Math.Clamp(MaxFiles, 1, limits.MaxGrabberFiles);
        var rate = Math.Clamp(MaxRequestsPerSecond, 0.01, limits.MaxGrabberRequestsPerSecond);
        var pages = Math.Clamp(MaxHtmlPagesToVisit, 1, 2_000);
        return this with
        {
            MaxDepth = depth,
            MaxFiles = files,
            MaxRequestsPerSecond = rate,
            MaxHtmlPagesToVisit = pages,
            MaxHtmlPageBytes = 4_194_304,
            MaxRobotsTxtBytes = 524_288
        };
    }
}

public sealed record GrabberFilterOptions(
    IReadOnlyList<string>? FileExtensions = null,
    IReadOnlyList<string>? ExcludeExtensions = null,
    string? NameContains = null)
{
    public bool Matches(Uri uri)
    {
        var name = Path.GetFileName(uri.AbsolutePath);
        if (string.IsNullOrEmpty(name)) return false;
        var extension = Path.GetExtension(name);
        if (FileExtensions is { Count: > 0 } && !FileExtensions.Any(e =>
                extension.Equals(e.StartsWith('.') ? e : "." + e, StringComparison.OrdinalIgnoreCase))) return false;
        if (ExcludeExtensions is { Count: > 0 } && ExcludeExtensions.Any(e =>
                extension.Equals(e.StartsWith('.') ? e : "." + e, StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(NameContains)
            && !name.Contains(NameContains, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}

public sealed record ExtractedLink(Uri Uri, ExtractedLinkKind Kind, string RawValue);

public sealed record GrabberDiscoveryItem(
    Guid Id, Uri Uri, string RelativePath, long? ContentLength, string? ContentType);

public sealed record GrabberDiscoveryProgress(int PagesVisited, int FilesDiscovered, Uri CurrentUri);

public sealed record GrabberSkippedSummary(
    int SkippedByRobots = 0,
    int SkippedOutOfDomain = 0,
    int SkippedBySsrfOrScheme = 0,
    int SkippedByHttpsDowngrade = 0,
    int SkippedByFilter = 0,
    int SkippedByDepthCap = 0,
    int SkippedByFileCap = 0);

public sealed record GrabberPreviewPlan(
    Guid PlanId,
    Uri SeedUri,
    GrabberScopeOptions NormalizedScope,
    RobotsFetchOutcome RobotsOutcome,
    IReadOnlyList<GrabberDiscoveryItem> Items,
    GrabberSkippedSummary SkippedSummary,
    bool TruncatedByCap);

public sealed record GrabberExecutionOptions(
    IReadOnlyList<Guid>? SelectedItemIds = null,
    int MaxConcurrentDownloads = 3,
    long? MaxTotalBytes = null);

public sealed record GrabberFileOutcome(
    Guid ItemId, Uri Uri, GrabberFileOutcomeKind Kind, string? FinalPath, string? ErrorCode);

public sealed record GrabberExecutionProgress(int Completed, int Failed, int Skipped, int Total, Guid ItemId);

public sealed record GrabberExecutionResult(
    bool IsSuccess,
    IReadOnlyList<GrabberFileOutcome> Outcomes,
    long TotalBytes,
    bool StoppedByError,
    string? Reason);
