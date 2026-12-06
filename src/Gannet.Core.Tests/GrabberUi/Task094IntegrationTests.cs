using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.GrabberUi;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.GrabberUi;

// TASK 0.94 (F22, §5): the 14 FROZEN integration pins —
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. R-94-45 shares the frozen
// method name Grabber_NoNewCrawlerEngine with unit pin R-94-19; per the frozen
// spec (and the 0.91 R-91-30/R-91-51, 0.92 R-92-24/R-92-47, 0.93
// R-93-18/R-93-39 precedents) ONE method covers both, and it lives in
// Task094SiteGrabberTests.cs. Hence 13 [Fact] methods here; all 14 pins are
// covered. Source-level pins read shipped repo files from disk.
public sealed class Task094IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task094IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "grabber094-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static GrabberCrawlerConfig Cfg(bool master = true, int depth = 3, int breadth = 100,
        bool robots = true, bool sameDomain = true)
        => new(1, master, depth, breadth, robots, sameDomain);

    private (GrabberUiService svc, TorrentJournal journal) NewService(GrabberCrawlerConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new GrabberUiService(config ?? Cfg(), () => T0, journal), journal);
    }

    private const string SeedUrl = "https://site.example.invalid/start";
    private const string UserSource = "grabber-crawl-button";

    private static string FindRepoRoot()
    {
        var candidates = new List<string>();
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) candidates.Add(d.FullName);
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent) candidates.Add(d.FullName);
        foreach (var c in candidates)
            if (File.Exists(Path.Combine(c, "Gannet.sln"))) return c;
        throw new DirectoryNotFoundException("repo root not found");
    }
    private static string ReadRepoFile(params string[] parts)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        if (parts.Length > 0 && parts[0] == "docs" && !File.Exists(path))
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        return File.ReadAllText(path);
    }
    private static string CoreGrabberSource(string name) => ReadRepoFile("src", "Gannet.Core", "Grabber", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

    private static string FindShellFile(string fileName)
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) throw new FileNotFoundException("Shell folder missing: " + root);
        var match = Directory.GetFiles(root, fileName, SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
        return match is null ? throw new FileNotFoundException("Shipped file missing: " + fileName) : File.ReadAllText(match);
    }

    private static string GrabberPanelXaml() => FindShellFile("GrabberUiPanel.xaml");
    private static string GrabberPanelCode() => FindShellFile("GrabberUiPanel.xaml.cs");
    private static string GrabberUiHostSource() => FindShellFile("GrabberUiHost.cs");

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F22 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> GrabberUiMethods() => typeof(GrabberFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.GrabberUi")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    private static IEnumerable<string> GrabberUiCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "GrabberUi");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    private static IEnumerable<string> CoreGrabberSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "Grabber");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    private static string GrabberProjectSource() => CoreGrabberSources()
        .First(src => src.Contains("class GrabberProject", StringComparison.Ordinal));

    // R-94-06
    [SkippableFact] public void Grabber_InvalidConfigInertNotClamped()
    {
        var (svc, journal) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Equal(0, svc.Config.Version);
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(0, svc.StartCount);
        Assert.Empty(journal.Query(kind: "grabber.crawl_started"));
    }

    // R-94-09 — SAFETY CORE
    [SkippableFact] public void Grabber_UserInitiatedOnly()
    {
        var (svc, _) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, "system", T0));
        Assert.Null(svc.StartCrawl("p2", SeedUrl, 3, 100, true, true, "auto", T0));
        Assert.Null(svc.StartCrawl("p3", SeedUrl, 3, 100, true, true, "", T0));
        Assert.Null(svc.StartCrawl("p4", SeedUrl, 3, 100, true, true, "   ", T0));
        var req = svc.StartCrawl("p5", SeedUrl, 3, 100, true, true, "grabber-panel", T0);
        Assert.NotNull(req);
        Assert.Equal("grabber-panel", req!.Source);
        Assert.Equal(1, svc.StartCount);
    }

    // R-94-12 — no mid-crawl mutation: scope is frozen at start.
    [SkippableFact] public void Grabber_NoMidCrawlMutation()
    {
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.NotNull(req);
        svc.StopCrawl("p1", GrabberFacts.StopUser, 5, T0.AddSeconds(2));
        Assert.Equal(3, svc.LastRequest!.MaxDepth);
        Assert.Equal(100, svc.LastRequest!.MaxBreadth);
        Assert.Equal(3, req!.MaxDepth);
        Assert.Contains("\"max_depth\":3", journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        Assert.Contains("no mid-crawl mutation", GrabberFacts.HonestLimitsDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Switch", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeScope", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase));
        AssertHasId(GrabberPanelXaml(), "GrabberStopButton");
    }

    // R-94-15 — REUSE assertion: shipped project store, no new schema.
    [SkippableFact] public void Grabber_ReusesProjectStore()
    {
        var store = FindShellFile("GrabberProjectStore.cs");
        Assert.Contains("SaveResult", store);
        Assert.Contains("LoadResult", store);
        Assert.Contains("Root", store);
        var host = GrabberUiHostSource();
        Assert.Contains("GrabberProjectStore", host);
        Assert.Contains("BuildProject", host);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("SaveResult", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("LoadResult", StringComparison.OrdinalIgnoreCase));
        Assert.All(GrabberUiCoreSources(), src => Assert.DoesNotContain("new GrabberProjectStore", src));
    }

    // R-94-18 — output is the shipped download pipeline, no new path.
    [SkippableFact] public void Grabber_OutputViaExistingPipeline()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("handed to the normal download pipeline", d);
        Assert.Contains("no new download path", d);
        Assert.Contains("AddDownloadAsync", ShellSource("MainWindow.xaml.cs"));
        Assert.Contains("AddDownloadAsync", GrabberUiHostSource());
        Assert.Contains("GrabberProjectStore", GrabberUiHostSource());
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Download", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Fetch", StringComparison.OrdinalIgnoreCase));
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Contains("\"new_download_path\":false",
            journal.Query(kind: "grabber.crawl_started").First().evidence_json);
    }

    // R-94-21 — state persists via the shipped result fields + journal kinds.
    [SkippableFact] public void Grabber_StatePersistedExistingFields()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        var stopped = svc.StopCrawl("p1", GrabberFacts.StopUser, 6, T0.AddSeconds(1));
        Assert.Equal("stopped", svc.ResultFor("p1")!.Status);
        Assert.Equal(GrabberFacts.StopUser, stopped.StopReason);
        Assert.Equal(6, stopped.DiscoveredCount);
        Assert.Equal(9, GrabberFacts.JournalKinds.Length);
        foreach (var kind in new[] { "grabber.crawl_started", "grabber.crawl_stopped", "grabber.scope_exhausted",
                                     "grabber.invalid_store", "grabber.config_changed" })
            Assert.Contains(kind, GrabberFacts.JournalKinds);
        Assert.True(journal.Query(kind: "grabber.crawl_started").Count > 0);
        Assert.True(journal.Query(kind: "grabber.crawl_stopped").Count > 0);
        var project = GrabberProjectSource();
        foreach (var field in new[] { "MaxPages", "MaxFiles", "CurrentSiteLevels", "OtherSiteLevels", "RespectRobots" })
            Assert.Contains(field, project);
    }

    // R-94-24 — SAFETY CORE: robots.txt respect is carried end-to-end.
    [SkippableFact] public void Grabber_RobotsTxtRespected()
    {
        Assert.Contains("robots.txt respect", GrabberFacts.HonestLimitsDisclosure);
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("RespectRobots", crawler);
        Assert.Contains("RobotsAllowedAsync", crawler);
        Assert.Contains("checkRobots", crawler);
        Assert.Contains("RespectRobots = request.RespectRobotsTxt", GrabberUiHostSource());
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.True(req!.RespectRobotsTxt);
        Assert.Contains("\"respect_robots\":true", journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        var req2 = svc.StartCrawl("p2", SeedUrl, 3, 100, false, true, UserSource, T0);
        Assert.False(req2!.RespectRobotsTxt);
        Assert.Contains(GrabberDoctor.Cases, c => c.Id == "robots_disallow");
        AssertHasId(GrabberPanelXaml(), "GrabberRespectRobotsToggle");
    }

    // R-94-27 — subscribes to the user-invocation event.
    [SkippableFact] public void Grabber_SubscribesToUserInvocation()
    {
        var (svc, _) = NewService();
        GrabberCrawlRequest? seen = null;
        svc.GrabberCrawlRequested += (_, r) => seen = r;
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.Same(req, seen);
        Assert.Contains("GrabberCrawlRequested", GrabberUiHostSource());
        Assert.Contains("GrabberCrawlRequested?.Invoke", GrabberPanelCode());
        var wired = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("GrabberCrawlRequested +=", wired);
        Assert.Contains("GrabberCrawlRequested -=", wired);
    }

    // R-94-30 — drives the existing pipeline with the bounded intent.
    [SkippableFact] public void Grabber_DrivesExistingPipeline()
    {
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 42, true, true, UserSource, T0);
        Assert.NotNull(req);
        var ev = journal.Query(kind: "grabber.crawl_started").First();
        Assert.Contains("\"new_crawler_engine\":false", ev.evidence_json);
        Assert.Contains("\"new_download_path\":false", ev.evidence_json);
        Assert.Contains("\"max_depth\":3", ev.evidence_json);
        Assert.Contains("\"max_breadth\":42", ev.evidence_json);
        var wired = GrabberUiHostSource() + ShellSource("MainWindow.xaml.cs");
        Assert.Contains("CrawlAsync", wired);
        Assert.Contains("GrabberProjectStore", wired);
        Assert.Contains("AddDownloadAsync", wired);
    }

    // R-94-33 — progress/status display (never in-progress on exhaustion).
    [SkippableFact] public void GrabberPanel_ProgressDisplay()
    {
        AssertHasId(GrabberPanelXaml(), "GrabberStatusDisplay");
        var panel = GrabberPanelCode();
        Assert.Contains("StatusDisplay.Text", panel);
        Assert.Contains("DiscoveredCount", panel);
        var (svc, _) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(GrabberFacts.StatusCrawling, svc.ResultFor("p1")!.Status);
        var ended = svc.StopCrawl("p1", GrabberFacts.StopScopeExhausted, 9, T0.AddSeconds(3));
        Assert.Equal("stopped", ended.Status);
        Assert.Equal(9, ended.DiscoveredCount);
        Assert.Contains("never rendered as in-progress", GrabberFacts.HonestLimitsDisclosure);
    }

    // R-94-36 — master toggle (panel affordance + inert when off).
    [SkippableFact] public void GrabberPanel_MasterToggle()
    {
        AssertHasId(GrabberPanelXaml(), "GrabberMasterToggle");
        Assert.Contains("OnMasterToggleChanged", GrabberPanelXaml());
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(0, svc.StartCount);
        Assert.Empty(journal.Query(kind: "grabber.crawl_started"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.StartCrawl("p2", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(1, svc.StartCount);
    }

    // R-94-39 — journal events with required fields (transaction readback).
    [SkippableFact] public void Grabber_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.NotNull(req);
        svc.StopCrawl("p1", GrabberFacts.StopUser, 5, T0.AddSeconds(3));
        var started = journal.Query(kind: "grabber.crawl_started").First();
        Assert.False(string.IsNullOrEmpty(started.event_id));
        Assert.Equal("user", started.actor);
        Assert.Equal("p1", started.torrent_id);
        Assert.Contains("\"seed_url\"", started.evidence_json);
        Assert.Contains("\"max_depth\":3", started.evidence_json);
        Assert.Contains("\"max_breadth\":100", started.evidence_json);
        Assert.Contains("\"respect_robots\":true", started.evidence_json);
        Assert.Contains("\"same_domain\":true", started.evidence_json);
        Assert.Contains("\"new_crawler_engine\":false", started.evidence_json);
        Assert.Contains("\"new_download_path\":false", started.evidence_json);
        Assert.Contains("\"source\"", started.evidence_json);
        var stopped = journal.Query(kind: "grabber.crawl_stopped").First();
        Assert.Contains("\"stop_reason\":\"user_stop\"", stopped.evidence_json);
        Assert.Contains("\"discovered\":5", stopped.evidence_json);
        Assert.Contains("\"new_download_path\":false", stopped.evidence_json);
        Assert.Empty(journal.Query(kind: "grabber.scope_exhausted"));
        Assert.NotNull(svc.StartCrawl("p2", SeedUrl, 3, 100, true, true, UserSource, T0.AddSeconds(4)));
        svc.StopCrawl("p2", GrabberFacts.StopScopeExhausted, 12, T0.AddSeconds(5));
        var exhausted = journal.Query(kind: "grabber.scope_exhausted").First();
        Assert.False(string.IsNullOrEmpty(exhausted.event_id));
        Assert.Equal("user", exhausted.actor);
        Assert.Contains("\"stop_reason\":\"scope_exhausted\"", exhausted.evidence_json);
        Assert.Contains("\"discovered\":12", exhausted.evidence_json);
    }

    // R-94-42 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void Grabber_Guards_At01GoldenMapsByteEqual()
    {
        const string expected = """
            auto-save-interval=60
            bt-detach-seed-only=true
            bt-enable-lpd=false
            bt-max-open-files=100
            bt-max-peers=55
            bt-min-crypto-level=plain
            bt-request-peer-speed-limit=50K
            bt-require-crypto=false
            bt-save-metadata=true
            bt-tracker-connect-timeout=60
            bt-tracker-timeout=60
            dht-listen-port=6881-6999
            disk-cache=16
            enable-dht=true
            enable-dht6=false
            enable-peer-exchange=true
            file-allocation=none
            follow-torrent=mem
            listen-port=6881-6999
            max-download-limit=0
            max-overall-download-limit=0
            max-overall-upload-limit=0
            max-upload-limit=0
            seed-time=0
            """;
        var golden = string.Join("\n", TorrentOptionBuilder.Build(new TorrentSettings(), false).Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
        Assert.Equal(expected.Replace("\r\n", "\n"), golden.Replace("\r\n", "\n"));
    }
}
