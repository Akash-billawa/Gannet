using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.SiteGrabber;

public sealed class SiteGrabberEngine : ISiteGrabberEngine
{
    private readonly UrlGuard _guard;
    private readonly UrlValidationContext _context;
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private readonly RedirectExecutor _redirects;
    private readonly RobotsPolicy _robots;
    private readonly GrabberScopeGuard _scopeGuard;
    private readonly GrabberRatePacer _pacer;
    private readonly IHybridDownloadRouter _router;
    private readonly ISafeFileGuard _fileGuard;
    private readonly string _destinationRoot;

    public SiteGrabberEngine(IHybridDownloadRouter router, string destinationRoot,
        HttpClient? client = null, TimeProvider? timeProvider = null)
        : this(router, destinationRoot, client, timeProvider, null, null, null, null, null) { }

    internal SiteGrabberEngine(IHybridDownloadRouter router, string destinationRoot,
        HttpClient? client, TimeProvider? timeProvider, UrlValidationContext? context,
        RobotsPolicy? robots, GrabberScopeGuard? scopeGuard, GrabberRatePacer? pacer,
        ISafeFileGuard? fileGuard)
    {
        _router = router;
        _destinationRoot = Path.GetFullPath(destinationRoot);
        Directory.CreateDirectory(_destinationRoot);
        _guard = new UrlGuard();
        _context = context ?? new UrlValidationContext(UrlSourceKind.UserTypedDirect);
        _ownsClient = client is null;
        _client = client ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(_guard, _context), disposeHandler: true);
        _redirects = new RedirectExecutor(new RedirectPolicy(_guard), new EphemeralSessionHeaderStore());
        _robots = robots ?? new RobotsPolicy(_guard, null, null, _context);
        _fileGuard = fileGuard ?? new SafeFileGuard();
        _scopeGuard = scopeGuard ?? new GrabberScopeGuard(_guard, _fileGuard, _context);
        _pacer = pacer ?? new GrabberRatePacer(timeProvider, 4);
    }

    public async Task<GrabberPreviewPlan> DiscoverAsync(Uri seedUri, GrabberScopeOptions scope,
        GrabberFilterOptions? filter = null, IProgress<GrabberDiscoveryProgress>? progress = null,
        CancellationToken ct = default)
    {
        var normalized = scope.Normalize();
        var seedCheck = _guard.Validate(seedUri.ToString(), _context with { Source = UrlSourceKind.UserTypedDirect });
        if (!seedCheck.IsAllowed || seedCheck.NormalizedUri is null)
            throw new ArgumentException("The site address is not allowed.", nameof(seedUri));

        var robots = normalized.RespectRobotsTxt
            ? await _robots.FetchAsync(seedUri, normalized.MaxRobotsTxtBytes, ct).ConfigureAwait(false)
            : new RobotsRuleset { Outcome = RobotsFetchOutcome.Disabled };
        _pacer.SetCrawlDelay(robots.CrawlDelay);

        var skipped = new GrabberSkippedSummary();
        var files = new List<GrabberDiscoveryItem>();
        var fileUris = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(Uri Uri, int Depth)>();
        queue.Enqueue((seedUri, 0));
        var pages = 0;
        var truncated = false;

        while (queue.Count > 0 && pages < normalized.MaxHtmlPagesToVisit && files.Count < normalized.MaxFiles)
        {
            ct.ThrowIfCancellationRequested();
            var (uri, depth) = queue.Dequeue();
            if (!visited.Add(Canonical(uri))) continue;
            if (depth > normalized.MaxDepth) { skipped = skipped with { SkippedByDepthCap = skipped.SkippedByDepthCap + 1 }; continue; }

            await _pacer.WaitTurnAsync(ct).ConfigureAwait(false);
            var fetched = await FetchAsync(uri, normalized.MaxHtmlPageBytes, ct).ConfigureAwait(false);
            if (fetched is null) continue;
            var finalUri = fetched.Value.Uri;
            var finalCheck = _scopeGuard.Validate(seedUri, finalUri, normalized, robots, null);
            if (finalCheck == GrabberSkipReason.OutOfDomainScope)
                skipped = skipped with { SkippedOutOfDomain = skipped.SkippedOutOfDomain + 1 };
            else if (finalCheck != GrabberSkipReason.None)
                skipped = CountSkip(skipped, finalCheck);
            if (finalCheck != GrabberSkipReason.None) continue;

            pages++;
            var type = fetched.Value.ContentType ?? string.Empty;
            if (type.Contains("html", StringComparison.OrdinalIgnoreCase))
            {
                var links = HtmlLinkExtractor.Extract(fetched.Value.Text, finalUri);
                Console.WriteLine($"[SG-TRACE] {uri} links={links.Count}: {string.Join(" | ", links.Select(l => l.Uri.AbsoluteUri))}");
                foreach (var link in links)
                {
                    if (files.Count >= normalized.MaxFiles)
                    {
                        skipped = skipped with { SkippedByFileCap = skipped.SkippedByFileCap + 1 };
                        truncated = true;
                        break;
                    }
                    var reason = _scopeGuard.Validate(seedUri, link.Uri, normalized, robots, null);
                    if (reason != GrabberSkipReason.None) { skipped = CountSkip(skipped, reason); continue; }
                    if (IsFileLink(link, filter) && fileUris.Add(Canonical(link.Uri)))
                    {
                        files.Add(new GrabberDiscoveryItem(Guid.NewGuid(), link.Uri,
                            _scopeGuard.BuildSafeRelativePath(link.Uri, _destinationRoot),
                            null, null));
                    }
                    if (link.Kind == ExtractedLinkKind.PageOrFile && depth + 1 <= normalized.MaxDepth)
                        queue.Enqueue((link.Uri, depth + 1));
                }
            }
            else if (filter is not null && filter.Matches(finalUri) && fileUris.Add(Canonical(finalUri)))
            {
                files.Add(new GrabberDiscoveryItem(Guid.NewGuid(), finalUri,
                    _scopeGuard.BuildSafeRelativePath(finalUri, _destinationRoot), null, type));
            }
            progress?.Report(new GrabberDiscoveryProgress(pages, files.Count, uri));
        }
        if (queue.Count > 0 || pages >= normalized.MaxHtmlPagesToVisit) truncated = true;

        return new GrabberPreviewPlan(Guid.NewGuid(), seedUri, normalized, robots.Outcome,
            files, skipped, truncated);
    }

    public async Task<GrabberExecutionResult> ExecutePlanAsync(GrabberPreviewPlan plan,
        GrabberExecutionOptions options, IProgress<GrabberExecutionProgress>? progress = null,
        CancellationToken ct = default)
    {
        var concurrency = Math.Clamp(options.MaxConcurrentDownloads, 1,
            ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads);
        var selected = plan.Items.Where(i => options.SelectedItemIds is null || options.SelectedItemIds.Contains(i.Id)).ToArray();
        using var slots = new SemaphoreSlim(concurrency, concurrency);
        var outcomes = new List<GrabberFileOutcome>();
        var consumed = 0L;
        var gate = new object();
        var stop = false;
        string? stopReason = null;
        var completed = 0; var failed = 0; var skipped = 0;

        var workers = selected.Select(async item =>
        {
            await slots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref stop) || ct.IsCancellationRequested) return;
                    var full = Path.Combine(_destinationRoot, item.RelativePath);
                    _fileGuard.ValidatePathWithinRoot(_destinationRoot, full);
                    _fileGuard.AssertNoReparsePointsInPath(_destinationRoot, full);
                    await _pacer.WaitTurnAsync(ct).ConfigureAwait(false);
                    lock (gate)
                    {
                        if (options.MaxTotalBytes.HasValue && consumed + (item.ContentLength ?? 0) > options.MaxTotalBytes.Value)
                        {
                            outcomes.Add(new GrabberFileOutcome(item.Id, item.Uri, GrabberFileOutcomeKind.SkippedByBudget, null, null));
                            skipped++;
                            return;
                        }
                    }
                    var fileName = Path.GetFileName(item.RelativePath);
                    var downloadRoot = Path.GetDirectoryName(full)!;
                    Directory.CreateDirectory(downloadRoot);
                    var result = await _router.ExecuteAsync(new DownloadTransferRequest(item.Id, item.Uri,
                        downloadRoot, fileName, item.ContentLength), null, ct).ConfigureAwait(false);
                    lock (gate)
                    {
                        consumed += result.BytesTransferred;
                        if (result.State == DownloadLifecycleState.Completed)
                        {
                            outcomes.Add(new GrabberFileOutcome(item.Id, item.Uri, GrabberFileOutcomeKind.Completed,
                                result.FinalFilePath, null));
                            completed++;
                        }
                        else
                        {
                            outcomes.Add(new GrabberFileOutcome(item.Id, item.Uri, GrabberFileOutcomeKind.Failed,
                                null, result.ErrorCode));
                            failed++;
                            if (result.ErrorCode == "ERR_DISK_FULL") { stop = true; stopReason = "DiskFull"; }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    lock (gate)
                    {
                        outcomes.Add(new GrabberFileOutcome(item.Id, item.Uri, GrabberFileOutcomeKind.Canceled, null, null));
                        skipped++;
                    }
                }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        outcomes.Add(new GrabberFileOutcome(item.Id, item.Uri, GrabberFileOutcomeKind.Failed, null, ex.Message));
                        failed++;
                    }
                }
                finally
                {
                    progress?.Report(new GrabberExecutionProgress(completed, failed, skipped, selected.Length, item.Id));
                    slots.Release();
                }
        });
        await Task.WhenAll(workers).ConfigureAwait(false);

        return new GrabberExecutionResult(!stop && outcomes.All(o => o.Kind != GrabberFileOutcomeKind.Failed),
            outcomes, consumed, stop, stopReason);
    }

    private async Task<(string Text, string? ContentType, Uri Uri)?> FetchAsync(Uri uri, int maxBytes, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _redirects.SendAsync(_client, request, Guid.NewGuid(), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var finalUri = response.RequestMessage?.RequestUri ?? uri;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > maxBytes) return null;
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }
            return (System.Text.Encoding.UTF8.GetString(buffer.ToArray()),
                response.Content.Headers.ContentType?.MediaType, finalUri);
        }
        catch (Exception) { return null; }
    }

    private static bool IsFileLink(ExtractedLink link, GrabberFilterOptions? filter)
        => filter?.Matches(link.Uri) == true;

    private static string Canonical(Uri uri)
    {
        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        return builder.Uri.AbsoluteUri;
    }

    private static GrabberSkippedSummary CountSkip(GrabberSkippedSummary summary, GrabberSkipReason reason)
        => reason switch
        {
            GrabberSkipReason.BlockedByRobotsTxt => summary with { SkippedByRobots = summary.SkippedByRobots + 1 },
            GrabberSkipReason.OutOfDomainScope or GrabberSkipReason.OutOfPathScope =>
                summary with { SkippedOutOfDomain = summary.SkippedOutOfDomain + 1 },
            GrabberSkipReason.SsrfOrSchemeBlocked => summary with { SkippedBySsrfOrScheme = summary.SkippedBySsrfOrScheme + 1 },
            GrabberSkipReason.HttpsDowngradeBlocked => summary with { SkippedByHttpsDowngrade = summary.SkippedByHttpsDowngrade + 1 },
            GrabberSkipReason.Filtered => summary with { SkippedByFilter = summary.SkippedByFilter + 1 },
            GrabberSkipReason.DepthCap => summary with { SkippedByDepthCap = summary.SkippedByDepthCap + 1 },
            GrabberSkipReason.FileCap => summary with { SkippedByFileCap = summary.SkippedByFileCap + 1 },
            _ => summary
        };
}
