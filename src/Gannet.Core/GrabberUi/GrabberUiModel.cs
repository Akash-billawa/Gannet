using System;
using System.Collections.Generic;

namespace Gannet.Core.GrabberUi;

// TASK 0.94 (F22) — UI integration over the SHIPPED GrabberCrawler engine.
// No new crawler engine, no new download path, no polling loop (AD-94-01).
public sealed record GrabberCrawlerConfig(
    int Version = 1,
    bool MasterEnabled = true,
    int DefaultMaxDepth = 3,
    int DefaultMaxBreadth = 100,
    bool RespectRobotsTxt = true,
    bool SameDomainOnly = true)
{
    public static GrabberCrawlerConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (DefaultMaxDepth <= 0) errors.Add("depth<=0");
        if (DefaultMaxBreadth <= 0) errors.Add("breadth<=0");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record GrabberCrawlRequest(
    string ProjectId,
    string SeedUrl,
    int MaxDepth,
    int MaxBreadth,
    bool RespectRobotsTxt,
    bool SameDomainOnly,
    string Source,
    DateTimeOffset AtUtc);

public sealed record GrabberCrawlResult(
    string ProjectId,
    string SeedUrl,
    string Status,
    string StopReason,
    int DiscoveredCount,
    DateTimeOffset AtUtc);

public static class GrabberFacts
{
    public const string StopUser = "user_stop";
    public const string StopScopeExhausted = "scope_exhausted";
    public const string StatusCrawling = "crawling";
    public const string StatusRejected = "rejected";

    public const string HonestLimitsDisclosure =
        "This is a bounded, user-initiated crawl that drives the EXISTING shipped GrabberCrawler engine — " +
        "it adds no new crawler engine, no new download path, and no background polling loop. Discovered " +
        "media is handed to the normal download pipeline. Scope is bounded: current-site and other-site " +
        "depth levels, MaxPages/MaxFiles breadth-equivalent limits, robots.txt respect (when configured), " +
        "and same-domain scoping. Crawling is pre-crawl scoped only — no mid-crawl mutation. There is no " +
        "automatic crawling; you must explicitly invoke it. If Gannet closes, the crawl stops; a crawl that " +
        "exceeds depth/breadth or is disallowed by robots.txt is never rendered as in-progress.";

    public static readonly string[] JournalKinds =
    {
        "grabber.crawl_started", "grabber.crawl_stopped", "grabber.scope_exhausted",
        "grabber.url_discovered", "grabber.download_initiated", "grabber.config_changed",
        "grabber.flag_changed", "grabber.recovered", "grabber.invalid_store"
    };
}
