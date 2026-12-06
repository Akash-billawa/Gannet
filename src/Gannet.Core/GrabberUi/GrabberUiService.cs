using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.GrabberUi;

// TASK 0.94 (F22, §4): UI integration, NOT actuation. Drives the SHIPPED
// GrabberCrawler engine via the host; no new muxer/probe/crawler engine,
// no new download path, no polling loop, no C1/Gate/hold (AD-94-01).
public sealed class GrabberUiService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private GrabberCrawlerConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, GrabberCrawlResult> _crawls =
        new(StringComparer.OrdinalIgnoreCase);

    public GrabberUiService(
        GrabberCrawlerConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public GrabberCrawlerConfig Config => _config;
    public int StartCount { get; private set; }
    public int StopCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public GrabberCrawlRequest? LastRequest { get; private set; }
    public GrabberCrawlResult? LastResult { get; private set; }

    public event EventHandler<GrabberCrawlRequest>? GrabberCrawlRequested;
    public event EventHandler<GrabberCrawlResult>? CrawlPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public GrabberCrawlResult? ResultFor(string projectId)
        => _crawls.TryGetValue(projectId, out var r) ? r : null;

    // Scope validation before intent (no network, no engine mutation).
    public bool IsValidScope(string? seedUrl, int depth, int breadth)
        => !string.IsNullOrWhiteSpace(seedUrl)
            && (seedUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || seedUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || seedUrl.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            && depth > 0 && breadth > 0;

    // Pre-crawl user intent. Returns null for non-user source / master off /
    // invalid config / invalid scope — no automatic crawl (R-94-09/10).
    public GrabberCrawlRequest? StartCrawl(
        string projectId, string seedUrl, int depth, int breadth,
        bool respectRobots, bool sameDomainOnly, string source, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        if (!IsValidScope(seedUrl, depth, breadth)) return null;
        var ts = now ?? _clock();
        StartCount++;
        var request = new GrabberCrawlRequest(projectId, seedUrl.Trim(), depth, breadth,
            respectRobots, sameDomainOnly, source, ts);
        LastRequest = request;
        _crawls[projectId] = new GrabberCrawlResult(projectId, request.SeedUrl,
            GrabberFacts.StatusCrawling, "", 0, ts);
        Journal("grabber.crawl_started", projectId, new
        {
            seed_url = request.SeedUrl, max_depth = depth, max_breadth = breadth,
            respect_robots = respectRobots, same_domain = sameDomainOnly,
            new_crawler_engine = false, new_download_path = false, source
        });
        GrabberCrawlRequested?.Invoke(this, request);
        return request;
    }

    // Change-only stop. reason = user_stop | scope_exhausted.
    public GrabberCrawlResult StopCrawl(
        string projectId, string reason, int discoveredCount = 0, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var normalized = reason == GrabberFacts.StopScopeExhausted
            ? GrabberFacts.StopScopeExhausted : GrabberFacts.StopUser;
        var prior = ResultFor(projectId);
        if (prior is not null && prior.Status != GrabberFacts.StatusCrawling
            && prior.StopReason == normalized && prior.DiscoveredCount == discoveredCount)
            return prior;
        var seed = prior?.SeedUrl ?? "";
        var result = new GrabberCrawlResult(projectId, seed, "stopped",
            normalized, discoveredCount, ts);
        _crawls[projectId] = result;
        LastResult = result;
        StopCount++;
        Journal(normalized == GrabberFacts.StopScopeExhausted
                ? "grabber.scope_exhausted" : "grabber.crawl_stopped",
            projectId, new
            {
                stop_reason = normalized, discovered = discoveredCount,
                new_download_path = false
            });
        CrawlPublished?.Invoke(this, result);
        return result;
    }

    public GrabberCrawlResult RecordNoCrawl(string projectId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var result = new GrabberCrawlResult(projectId, "", "default", "no_crawl", 0, ts);
        _crawls[projectId] = result;
        LastResult = result;
        Journal("grabber.flag_changed", projectId, new
        { flag = "default_behavior", reason = "no-crawl" });
        return result;
    }

    public void ApplyConfigNow(GrabberCrawlerConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("grabber.config_changed", "grabber:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private GrabberCrawlerConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(GrabberCrawlerConfig config, DateTimeOffset? now = null)
    {
        if (_disposed) return;
        _pendingConfig = config;
        _pendingAt = now ?? _clock();
    }

    public bool Settle(DateTimeOffset? now = null)
    {
        if (_disposed || _pendingConfig is null) return false;
        var ts = now ?? _clock();
        if ((ts - _pendingAt).TotalMilliseconds < ConfigDebounceMs) return false;
        var settled = _pendingConfig;
        _pendingConfig = null;
        if (settled == _config) return false;
        _config = settled;
        Journal("grabber.config_changed", "grabber:all", new
        { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string projectId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: projectId, actor: "user", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _crawls.Clear();
        LastRequest = null;
        LastResult = null;
        GrabberCrawlRequested = null;
        CrawlPublished = null;
    }
}
