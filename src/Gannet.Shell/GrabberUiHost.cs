using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using Gannet.Core.Grabber;
using Gannet.Core.GrabberUi;
using Gannet.Core.Journal;

namespace Gannet.Shell;

// TASK 0.94 (F22 / PANEL-GRABBER): the SHIPPED app composition root for the
// bounded, user-initiated Site Grabber UI integration. UI integration ONLY —
// no new crawler engine, no new muxer/probe, no new download path, no
// background polling loop, no C1/Gate/hold changes (AD-94-01).
//
// The REAL engine is the shipped GrabberCrawler in Core. This host owns only
// the versioned UI config store, the UI service (pre-crawl intent + change-only
// stop + journal) and the translation of a GrabberCrawlRequest into a
// GrabberProject that MainWindow drives through the shipped
// GrabberCrawler.CrawlAsync -> GrabberProjectStore.SaveResult -> existing
// AddDownloadAsync path. Mirrors the shipped 0.92/0.93 host pattern.
public sealed class GrabberUiHost : IDisposable
{
    private readonly GrabberUiStore _store;
    private readonly GrabberUiService _service;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _crawls =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    // Static UI-side request edge. The panel publishes a USER-INITIATED crawl
    // request here; MainWindow consumes it and drives the shipped crawl + add
    // path. Declared as a delegate field (not a C# event) so UI code can publish,
    // mirroring DvrHost.DvrCaptureRequested / AudioExtractRequested exactly.
    public static Action<GrabberCrawlRequest>? GrabberCrawlRequested;

    public GrabberUiHost(string profileRoot, TorrentJournal journal)
    {
        _store = new GrabberUiStore(Path.Combine(profileRoot, "grabber-ui.json"), journal);
        _service = new GrabberUiService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow,
            journal: journal);
    }

    public GrabberUiService Service => _service;
    public GrabberCrawlerConfig Config => _service.Config;
    public GrabberUiStore Store => _store;

    /// <summary>
    /// Pre-crawl user intent. Records one bounded request and returns it for the
    /// panel to publish on GrabberCrawlRequested. Returns null for master off /
    /// invalid config / non-user source / out-of-scope input — no crawl starts.
    /// No network I/O and no engine mutation happens here.
    /// </summary>
    public GrabberCrawlRequest? StartCrawl(string seedUrl, int depth, int breadth,
        bool respectRobots, bool sameDomain, string source)
    {
        var projectId = "grabber-ui-" + Guid.NewGuid().ToString("N");
        var request = _service.StartCrawl(projectId, seedUrl, depth, breadth,
            respectRobots, sameDomain, source, DateTimeOffset.UtcNow);
        if (request is null) return null;
        // One finite cancellation handle per request, owned by the host so a
        // user stop can end the shipped crawl without any polling loop.
        _crawls[request.ProjectId] = new CancellationTokenSource();
        return request;
    }

    /// <summary>Change-only stop. reason = GrabberFacts.StopUser | StopScopeExhausted.</summary>
    public Gannet.Core.GrabberUi.GrabberCrawlResult StopCrawl(string projectId, string reason, int discovered = 0)
    {
        if (string.Equals(reason, GrabberFacts.StopUser, StringComparison.Ordinal)
            && _crawls.TryGetValue(projectId, out var cts))
        {
            try { cts.Cancel(); } catch { /* already completed */ }
        }
        return _service.StopCrawl(projectId, reason, discovered, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Token handed to the shipped GrabberCrawler.CrawlAsync. Cancellation is
    /// the caller's decision (user stop); there is no timer or background loop.
    /// </summary>
    public CancellationToken TokenFor(string projectId)
        => _crawls.TryGetValue(projectId, out var cts) ? cts.Token : CancellationToken.None;

    public void ApplyConfigNow(GrabberCrawlerConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    /// <summary>
    /// Maps a UI request onto the SHIPPED GrabberProject model — the exact model
    /// the wizard and GrabberDialog already feed to the crawler. Depth is the
    /// current-site level counter; breadth bounds MaxPages/MaxFiles equivalently.
    /// Same-domain scoping sets the other-site level counter to zero.
    /// </summary>
    public static GrabberProject BuildProject(GrabberCrawlRequest request, string? saveDirectory = null)
        => new()
        {
            Id = request.ProjectId,
            Name = "Site Grabber (F22)",
            StartUrl = request.SeedUrl,
            Template = "custom",
            SaveDirectory = saveDirectory ?? "",
            SaveMode = "folder",
            UseRelativeSubfolders = true,
            AddCheckedToMainList = false,
            CurrentSiteLevels = request.MaxDepth,
            OtherSiteLevels = request.SameDomainOnly ? 0 : request.MaxDepth,
            ExploreSubdomains = false,
            SameSiteFilesOnly = request.SameDomainOnly,
            FileInclude = ["*"],
            PageInclude = [],
            PageExclude = [],
            FileExclude = [],
            DownloadUrlInclude = [],
            DownloadUrlExclude = [],
            RespectRobots = request.RespectRobotsTxt,
            MaxPages = request.MaxBreadth,
            MaxFiles = request.MaxBreadth,
            MaxConcurrentRequests = 4,
            RequestDelayMs = 100
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GrabberCrawlRequested = null;
        foreach (var cts in _crawls.Values)
        {
            try { cts.Cancel(); cts.Dispose(); } catch { }
        }
        _crawls.Clear();
        _service.Dispose();
    }
}
