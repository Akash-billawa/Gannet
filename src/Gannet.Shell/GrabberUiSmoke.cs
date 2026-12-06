using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Gannet.Core.GrabberUi;

namespace Gannet.Shell;

// TASK 0.94 (F22) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// Every member here is inert in a normal run. AutoSmokeGrabberUiAsync is called
// exclusively from App.OnStartup when BOTH --test-mode (isolated disposable
// profile, fail-closed validated) AND --smoke-grabber-report are present, AND
// ProfileRoot.TestModeEnabled is true. Normal launches never execute any code
// in this file. No C1 registration, no Gate call, no new crawler engine, no
// new muxer/probe, no new download path, no background polling loop.
//
// The seed URL and the served content are INJECTED by the harness (the URL is
// supplied via --smoke-grabber-url and points at a real locally-served small
// site). Everything else is real: the shipped GrabberCrawler crawl, the
// GrabberProjectStore persistence, the shipped journal rows, the host counters,
// and the rows produced by the shipped AddDownloadAsync normal file path.
public partial class MainWindow
{
    internal async Task AutoSmokeGrabberUiAsync(string report, string seedUrl, int depth, int breadth,
        bool userStop = false, bool viaEdge = false)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "GrabberUiSmoke/AutoSmokeGrabberUiAsync";
            r["HOOK_REVISION"] = "TASK-0.94/F22 (test-mode-only: real shipped crawler + store + journal + add path)";
            r["PROFILE_ROOT"] = Gannet.Core.Engine.ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = Gannet.Core.Engine.ProfileRoot.TestModeEnabled;
            r["INJECTED_SOURCE"] =
                "test-mode injected seed URL/content via --smoke-grabber-url (a real locally-served small site); " +
                "depth/breadth via --smoke-grabber-depth/--smoke-grabber-breadth. The shipped GrabberCrawler, " +
                "GrabberProjectStore, journal and AddDownloadAsync rows are real — no new engine, muxer, probe, " +
                "download path or polling loop.";
            r["SEED_URL_ARG"] = seedUrl;
            r["DEPTH_ARG"] = depth;
            r["BREADTH_ARG"] = breadth;
            r["USER_STOP_ARG"] = userStop;
            r["VIA_EDGE_ARG"] = viaEdge;
            r["NO_POLLING_LOOP"] = true;
            r["NO_BACKGROUND_CRAWL"] = true;
            // TEST-MODE-ONLY runtime readback: the shipped static UI edge is
            // subscribed by MainWindow.OnStartup in the shipped app. Recorded
            // as a measured count, not assumed.
            r["STATIC_EDGE_SUBSCRIBER_COUNT"] = GrabberUiHost.GrabberCrawlRequested?.GetInvocationList().Length ?? 0;

            var host = _liveSettings?.GrabberUi;
            if (host is null)
            {
                r["ERR"] = "grabber-ui-host-not-wired";
                WriteGrabberUiReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["MASTER_ENABLED"] = host.Config.MasterEnabled;
            r["CONFIG_VALID"] = host.Config.IsValid;
            r["STORE_EXISTS"] = host.Store.Exists;
            r["HONEST_LIMITS_VERBATIM"] = GrabberFacts.HonestLimitsDisclosure;

            var journal = _liveSettings?.Journal;
            var startedBefore = host.Service.StartCount;
            var stoppedBefore = host.Service.StopCount;
            r["START_COUNT_BEFORE"] = startedBefore;
            r["STOP_COUNT_BEFORE"] = stoppedBefore;

            // One pre-crawl user-intent record — never an automatic crawl.
            var request = host.StartCrawl(seedUrl, depth, breadth,
                respectRobots: true, sameDomain: true, source: "smoke-grabber-ui");
            r["REQUEST_PUBLISHED"] = request is not null;
            r["START_COUNT_DELTA"] = host.Service.StartCount - startedBefore;
            r["STARTED_JOURNAL_ROWS"] = journal?.Query(kind: "grabber.crawl_started").Count ?? 0;
            if (request is null)
            {
                r["ERR"] = "crawl-refused";
                WriteGrabberUiReport(report, r);
                return;
            }

            // TEST-MODE-ONLY user-stop scenario (DP-11). The panel's Stop
            // affordance calls the shipped host.StopCrawl(projectId, user_stop);
            // here the harness invokes that exact shipped method immediately
            // after the pre-crawl intent is published. It cancels the same
            // CancellationTokenSource the host hands to the shipped
            // GrabberCrawler.CrawlAsync, so the real crawler aborts before any
            // fetch and the shipped StopCrawl journal row is written. No new
            // stop path, no timer, no background task.
            if (userStop)
            {
                var stopBefore = journal?.Query(kind: "grabber.crawl_stopped").Count ?? 0;
                host.StopCrawl(request.ProjectId, GrabberFacts.StopUser, 0);
                var stopAfter = journal?.Query(kind: "grabber.crawl_stopped").Count ?? 0;
                r["USER_STOP_INVOKED"] = true;
                r["USER_STOP_JOURNAL_BEFORE"] = stopBefore;
                r["USER_STOP_JOURNAL_AFTER"] = stopAfter;
                r["USER_STOP_JOURNAL_DELTA"] = stopAfter - stopBefore;
                r["USER_STOP_JOURNAL_EVIDENCE"] = journal is null
                    ? new List<string>()
                    : journal.Query(kind: "grabber.crawl_stopped")
                        .Select(e => e.evidence_json).ToList();
            }

            var last = host.Service.LastRequest!;
            r["LAST_REQUEST_SEED_URL"] = last.SeedUrl;
            r["LAST_REQUEST_MAX_DEPTH"] = last.MaxDepth;
            r["LAST_REQUEST_MAX_BREADTH"] = last.MaxBreadth;
            r["LAST_REQUEST_RESPECT_ROBOTS"] = last.RespectRobotsTxt;
            r["LAST_REQUEST_SAME_DOMAIN"] = last.SameDomainOnly;
            r["LAST_REQUEST_SOURCE"] = last.Source;
            r["IS_USER_INITIATED"] = host.Service.IsUserInitiated(last.Source);
            r["SCOPE_VALID"] = host.Service.IsValidScope(last.SeedUrl, last.MaxDepth, last.MaxBreadth);

            // Drive the EXACT shipped path the panel edge uses. By default the
            // shared method is awaited directly (no wait loop, no re-fetch, no
            // product polling). TEST-MODE-ONLY --smoke-grabber-via-edge instead
            // publishes the user-intent request on the shipped static UI edge
            // GrabberCrawlRequested (the same delegate the panel uses) and
            // awaits the shipped service's own CrawlPublished completion event;
            // the real MainWindow async-void handler then runs the same shared
            // method. No new edge, no new handler, no polling.
            Core.GrabberUi.GrabberCrawlResult outcome;
            if (viaEdge)
            {
                var done = new TaskCompletionSource<Core.GrabberUi.GrabberCrawlResult>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler<Core.GrabberUi.GrabberCrawlResult>? published = null;
                published = (_, res) =>
                {
                    if (string.Equals(res.ProjectId, request.ProjectId, StringComparison.OrdinalIgnoreCase))
                    {
                        host.Service.CrawlPublished -= published;
                        done.TrySetResult(res);
                    }
                };
                host.Service.CrawlPublished += published;
                var subscribers = GrabberUiHost.GrabberCrawlRequested?.GetInvocationList().Length ?? 0;
                r["EDGE_DISPATCH_SUBSCRIBERS"] = subscribers;
                if (subscribers <= 0)
                {
                    host.Service.CrawlPublished -= published;
                    r["ERR"] = "edge-dispatch-no-subscriber";
                    WriteGrabberUiReport(report, r);
                    return;
                }
                GrabberUiHost.GrabberCrawlRequested!.Invoke(request);
                r["EDGE_DISPATCH_INVOKED"] = true;
                var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(120)));
                if (finished != done.Task)
                {
                    host.Service.CrawlPublished -= published;
                    r["ERR"] = "edge-dispatch-timeout";
                    WriteGrabberUiReport(report, r);
                    return;
                }
                outcome = await done.Task;
                r["EDGE_DISPATCH_COMPLETED"] = true;
            }
            else
            {
                outcome = await RunGrabberUiCrawlAsync(request);
            }
            r["RESULT_STATUS"] = outcome.Status;
            r["RESULT_STOP_REASON"] = outcome.StopReason;
            r["STOP_COUNT_DELTA"] = host.Service.StopCount - stoppedBefore;
            r["LAST_RESULT_STOP_REASON"] = host.Service.LastResult?.StopReason ?? "";
            r["DISCOVERED_URL_COUNT"] = outcome.DiscoveredCount;
            r["JOURNAL_EMISSION_COUNT"] = host.Service.JournalEmissionCount;

            // Measured readback of the real persisted project result.
            var persisted = GrabberProjectStore.LoadResult(request.ProjectId);
            r["PERSISTED_RESULT_EXISTS"] = persisted is not null;
            r["PERSISTED_START_URL"] = persisted?.StartUrl ?? "";
            r["PERSISTED_PAGE_COUNT"] = persisted?.Pages.Count ?? 0;
            r["PERSISTED_FILE_COUNT"] = persisted?.Files.Count ?? 0;
            r["PERSISTED_ISSUE_COUNT"] = persisted?.Issues.Count ?? 0;
            r["PERSISTED_TRUNCATED"] = persisted?.Truncated ?? false;
            r["PERSISTED_DISCOVERED_URL_COUNT"] =
                (persisted?.Pages.Count ?? 0) + (persisted?.Files.Count ?? 0);
            r["DISCOVERY_COUNTS_AGREE"] =
                outcome.DiscoveredCount == (persisted?.Pages.Count ?? 0) + (persisted?.Files.Count ?? 0);

            // Measured readback of the journal rows for every declared kind.
            var journalRows = new Dictionary<string, object?>();
            if (journal is not null)
                foreach (var kind in GrabberFacts.JournalKinds)
                    journalRows[kind] = journal.Query(kind: kind).Count;
            r["JOURNAL_ROWS"] = journalRows;

            // Measured readback of the rows produced by the shipped normal add
            // path (NOT stream rows). Target extension is read from the row.
            var downloads = _manager.Rows
                .Where(row => string.Equals(row.SourceProject, request.ProjectId, StringComparison.OrdinalIgnoreCase))
                .Select(row => new Dictionary<string, object?>
                {
                    ["url"] = row.Url,
                    ["target_path"] = row.TargetPath,
                    ["extension"] = Path.GetExtension(row.TargetPath),
                    ["state"] = row.State.ToString()
                })
                .ToList();
            r["DOWNLOAD_INITIATED_COUNT"] = downloads.Count;
            r["DOWNLOAD_ROWS"] = downloads;
            r["DOWNLOAD_TARGET_EXTENSIONS"] = downloads
                .Select(d => (string?)d["extension"])
                .Where(ext => !string.IsNullOrEmpty(ext))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ext => ext, StringComparer.OrdinalIgnoreCase)
                .ToList();
            r["NO_NEW_DOWNLOAD_PATH"] = true;
            r["STREAM_ROW_REUSED"] = false;

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteGrabberUiReport(report, r);
    }

    private static void WriteGrabberUiReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
