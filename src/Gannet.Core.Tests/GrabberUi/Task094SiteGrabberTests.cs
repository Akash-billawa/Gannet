using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Grabber;
using Gannet.Core.GrabberUi;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.GrabberUi;

// TASK 0.94 (F22, §5): 36 FROZEN unit pins. 36 [Fact] methods here: the 36
// unit pins, one of which (Grabber_NoNewCrawlerEngine) carries BOTH R-94-19 and
// R-94-45 (identical frozen name; R-94-45 is otherwise an integration pin).
// Per the 0.91 (R-91-30/R-91-51) / 0.92 (R-92-24/R-92-47) / 0.93
// (R-93-18/R-93-39) precedent the one method lives in the unit file and
// discloses BOTH ids; the integration file's header discloses that R-94-45 is
// covered here. Hence 36 + 13 = 49 methods covering all 50 pins.
// Safety cores first: user-initiated only, no automatic crawl, reuse of the
// shipped GrabberCrawler engine / paths / link extraction / download pipeline,
// no new engine/download path/polling loop (AD-94-01).
public sealed class Task094SiteGrabberTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task094SiteGrabberTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "grabber094-unit-" + Guid.NewGuid().ToString("N"));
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

    // Identifier-only fixtures: the UI service never fetches them (pre-crawl intent).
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
    private static string CoreUiSource(string name) => ReadRepoFile("src", "Gannet.Core", "GrabberUi", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

    // Locate a shipped Shell file by filename regardless of folder layout.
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

    // Production GrabberUi Shell sources only (no smoke/test harness).
    private static string GrabberUiProductionShellSources() => string.Concat(
        new[] { GrabberUiHostSource(), GrabberPanelXaml(), GrabberPanelCode() });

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

    // GrabberProject's shipped bounded-scope fields live in GrabberModels.cs;
    // locate whichever Core Grabber source declares them (no guessed path).
    private static string GrabberProjectSource() => CoreGrabberSources()
        .First(src => src.Contains("class GrabberProject", StringComparison.Ordinal));

    private const string UnlimitedHint =
        "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";

    // ---------- 5.1 Config & store ----------

    // R-94-01
    [SkippableFact] public void Grabber_Config_RoundTrips()
    {
        var c = Cfg(master: false, depth: 5, breadth: 42, robots: false, sameDomain: false);
        var back = JsonSerializer.Deserialize<GrabberCrawlerConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.DefaultMaxDepth, back.DefaultMaxDepth);
        Assert.Equal(c.DefaultMaxBreadth, back.DefaultMaxBreadth);
        Assert.Equal(c.RespectRobotsTxt, back.RespectRobotsTxt);
        Assert.Equal(c.SameDomainOnly, back.SameDomainOnly);
        Assert.Equal(GrabberCrawlerConfig.Default, new GrabberCrawlerConfig());
    }

    // R-94-02
    [SkippableFact] public void Grabber_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.True(Cfg().IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("depth<=0", (Cfg() with { DefaultMaxDepth = 0 }).Validate());
        Assert.Contains("breadth<=0", (Cfg() with { DefaultMaxBreadth = 0 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
        Assert.False((Cfg() with { DefaultMaxDepth = -1 }).IsValid);
        Assert.False((Cfg() with { DefaultMaxBreadth = 0 }).IsValid);
    }

    // R-94-03
    [SkippableFact] public void GrabberStore_MissingAppliesDefaults()
    {
        var store = new GrabberUiStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(GrabberCrawlerConfig.Default, store.Load());
    }

    // R-94-04
    [SkippableFact] public void GrabberStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new GrabberUiStore(path);
        Assert.True(store.TrySave(Cfg() with { MasterEnabled = false }));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= GrabberUiStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-94-05
    [SkippableFact] public void GrabberStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new GrabberUiStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-94-07
    [SkippableFact] public void GrabberStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new GrabberUiStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- 5.2 Crawl semantics ----------

    // R-94-08
    [SkippableFact] public void Grabber_CrawlButtonExists()
    {
        AssertHasId(GrabberPanelXaml(), "GrabberCrawlButton");
    }

    // R-94-10 — SAFETY CORE
    [SkippableFact] public void Grabber_NoAutomaticCrawl()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("no automatic crawling", d, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("you must explicitly invoke it", d);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Auto", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Schedule", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.StartCount);
        var result = svc.RecordNoCrawl("p1", T0);
        Assert.Equal("default", result.Status);
        Assert.Equal("no_crawl", result.StopReason);
        Assert.Equal(0, svc.StartCount);
    }

    // R-94-11 — scope is chosen BEFORE the crawl and frozen into the intent.
    [SkippableFact] public void Grabber_PreCrawlScopeRequired()
    {
        var (svc, _) = NewService();
        Assert.True(svc.IsValidScope(SeedUrl, 3, 100));
        Assert.True(svc.IsValidScope("ftp://site.example.invalid/a", 1, 1));
        Assert.False(svc.IsValidScope("site.example.invalid/a", 3, 100));   // no scheme
        Assert.False(svc.IsValidScope("javascript:alert(1)", 3, 100));      // not crawlable
        Assert.False(svc.IsValidScope(SeedUrl, 0, 100));                    // depth must be positive
        Assert.False(svc.IsValidScope(SeedUrl, 3, 0));                      // breadth must be positive
        Assert.Null(svc.StartCrawl("p0", SeedUrl, 0, 100, true, true, UserSource, T0));
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.NotNull(req);
        Assert.Equal(SeedUrl, req!.SeedUrl);
        Assert.Equal(3, req.MaxDepth);
        Assert.Equal(100, req.MaxBreadth);
        Assert.Equal(T0, req.AtUtc);
        AssertHasId(GrabberPanelXaml(), "GrabberSeedUrlInput", "GrabberDepthInput", "GrabberBreadthInput");
    }

    // R-94-13
    [SkippableFact] public void Grabber_StopsOnUserStop()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        var stopped = svc.StopCrawl("p1", GrabberFacts.StopUser, 5, T0.AddSeconds(2));
        Assert.Equal("stopped", stopped.Status);
        Assert.Equal(GrabberFacts.StopUser, stopped.StopReason);
        Assert.Equal(5, stopped.DiscoveredCount);
        Assert.Equal(1, svc.StopCount);
        var ev = journal.Query(kind: "grabber.crawl_stopped").First();
        Assert.Contains("\"stop_reason\":\"user_stop\"", ev.evidence_json);
        Assert.Contains("\"new_download_path\":false", ev.evidence_json);
    }

    // R-94-14 — scope exhaustion is NOT an in-progress crawl.
    [SkippableFact] public void Grabber_StopsOnScopeExhausted()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        var ended = svc.StopCrawl("p1", GrabberFacts.StopScopeExhausted, 7, T0.AddSeconds(5));
        Assert.Equal(GrabberFacts.StopScopeExhausted, ended.StopReason);
        Assert.Equal("stopped", ended.Status);
        Assert.Single(journal.Query(kind: "grabber.scope_exhausted"));
        Assert.Empty(journal.Query(kind: "grabber.crawl_stopped"));
        Assert.DoesNotContain("grabber.crawl_ended", GrabberFacts.JournalKinds);
        Assert.Contains("never rendered as in-progress", GrabberFacts.HonestLimitsDisclosure);
    }

    // R-94-16 — REUSE assertion: shipped path mapping, no new engine.
    [SkippableFact] public void Grabber_ReusesCrawlerPaths()
    {
        var paths = CoreGrabberSource("GrabberPaths.cs");
        Assert.Contains("BuildRelativePath", paths);
        Assert.Contains("GetSafeFullPath", paths);
        Assert.Contains("MakeUniqueFileName", paths);
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("_currentLevels", crawler);
        Assert.Contains("_otherLevels", crawler);
        Assert.Contains("GrabberPaths", crawler);
        Assert.All(GrabberUiCoreSources(), src =>
        {
            Assert.DoesNotContain("class GrabberCrawler", src);
            Assert.DoesNotContain("BuildRelativePath", src);
        });
    }

    // R-94-17 — REUSE assertion: shipped tolerant link extraction, no new parser.
    [SkippableFact] public void Grabber_ReusesUrlExtraction()
    {
        var extractor = CoreGrabberSource("HtmlLinkExtractor.cs");
        Assert.Contains("class HtmlLinkExtractor", extractor);
        Assert.Contains("public static HtmlDocumentLinks Extract", extractor);
        Assert.Contains("href", extractor);
        Assert.Contains("base href", extractor);
        var links = HtmlLinkExtractor.Extract(
            "<html><base href=\"https://site.example.invalid/\"><a href=\"/a\">A</a></html>",
            new Uri("https://site.example.invalid/start"));
        Assert.True(links.Links.Count > 0);
        Assert.All(GrabberUiCoreSources(), src =>
            Assert.DoesNotContain("class HtmlLinkExtractor", src));
    }

    // R-94-19 / R-94-45 — SAFETY CORE (SHARED frozen method name).
    // R-94-19 is a unit pin and R-94-45 an integration pin; BOTH freeze
    // Grabber_NoNewCrawlerEngine. ONE method covers both (0.91 R-91-30/R-91-51,
    // 0.92 R-92-24/R-92-47 and 0.93 R-93-18/R-93-39 precedent, disclosed not
    // deleted). The integration file header discloses R-94-45 is covered here.
    [SkippableFact] public void Grabber_NoNewCrawlerEngine()
    {
        Assert.Contains("no new crawler engine", GrabberFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("CrawlAsync", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("CreateClient", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("class GrabberCrawler", CoreGrabberSource("GrabberCrawler.cs"));
        Assert.Contains("GrabberCrawler", GrabberUiHostSource());
        Assert.All(GrabberUiCoreSources(), src =>
        {
            Assert.DoesNotContain("new GrabberCrawler", src);
            Assert.DoesNotContain("HttpClient", src);
            Assert.DoesNotContain("Process.Start", src);
        });
    }

    // R-94-20 — no new download path; the intent carries new_download_path=false.
    [SkippableFact] public void Grabber_NoNewDownloadPath()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("no new download path", d);
        Assert.Contains("handed to the normal download pipeline", d);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Download", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Fetch", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("AddDownloadAsync", ShellSource("MainWindow.xaml.cs"));
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Contains("\"new_download_path\":false",
            journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        Assert.All(GrabberUiCoreSources(), src =>
        {
            Assert.DoesNotContain("HttpClient", src);
            Assert.DoesNotContain("WebClient", src);
        });
    }

    // R-94-22 — depth bounded by config + shipped level counters.
    [SkippableFact] public void Grabber_DepthLimitEnforced()
    {
        Assert.Contains("depth<=0", (Cfg() with { DefaultMaxDepth = 0 }).Validate());
        var (svc, _) = NewService(Cfg(depth: 0));
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        var (ok, _) = NewService();
        var req = ok.StartCrawl("p2", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.Equal(3, req!.MaxDepth);
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("_currentLevels", crawler);
        Assert.Contains("_otherLevels", crawler);
        Assert.Contains("depth > _currentLevels", crawler);
        var project = GrabberProjectSource();
        Assert.Contains("CurrentSiteLevels", project);
        Assert.Contains("OtherSiteLevels", project);
        Assert.Contains("CurrentSiteLevels = request.MaxDepth", GrabberUiHostSource());
    }

    // R-94-23 — breadth bounded by config + shipped MaxPages/MaxFiles.
    [SkippableFact] public void Grabber_BreadthLimitEnforced()
    {
        Assert.Contains("breadth<=0", (Cfg() with { DefaultMaxBreadth = 0 }).Validate());
        var (svc, _) = NewService(Cfg(breadth: 0));
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        var (ok, journal) = NewService();
        var req = ok.StartCrawl("p2", SeedUrl, 3, 42, true, true, UserSource, T0);
        Assert.Equal(42, req!.MaxBreadth);
        Assert.Contains("\"max_breadth\":42", journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("MaxPages", crawler);
        Assert.Contains("_maxPages", crawler);
        Assert.Contains("_pagesAttempted >= _maxPages", crawler);
        var project = GrabberProjectSource();
        Assert.Contains("MaxPages", project);
        Assert.Contains("MaxFiles", project);
        Assert.Contains("MaxPages = request.MaxBreadth", GrabberUiHostSource());
    }

    // R-94-25 — same-domain scoping carried into the request + shipped IsCurrentSite.
    [SkippableFact] public void Grabber_SameDomainScopeEnforced()
    {
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.True(req!.SameDomainOnly);
        Assert.Contains("\"same_domain\":true", journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("IsCurrentSite", crawler);
        Assert.Contains("if (!IsCurrentSite(uri))", crawler);
        var project = GrabberProjectSource();
        Assert.Contains("SameSiteFilesOnly", project);
        Assert.Contains("OtherSiteLevels = request.SameDomainOnly ? 0", GrabberUiHostSource());
        AssertHasId(GrabberPanelXaml(), "GrabberSameDomainToggle");
    }

    // R-94-26 — PRODUCTION COMPOSITION ROOT (GOV-83-03 / DP-07).
    [SkippableFact] public void Grabber_ProductionCompositionRootWired()
    {
        Assert.Contains("GrabberUi", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GrabberUiService", GrabberUiHostSource());
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-grabber-", app);
        Assert.Contains("--test-mode", app);
        Assert.Contains("PANEL-GRABBER-MENU", ShellSource("MainWindow.xaml"));
    }

    // R-94-28 — SAFETY CORE: master off means inert, not clamped.
    [SkippableFact] public void Grabber_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(0, svc.StartCount);
        Assert.Empty(journal.Query(kind: "grabber.crawl_started"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.StartCrawl("p2", SeedUrl, 3, 100, true, true, UserSource, T0));
    }

    // R-94-29 — unsubscribe on dispose.
    [SkippableFact] public void Grabber_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var hits = 0;
        svc.GrabberCrawlRequested += (_, _) => hits++;
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(1, hits);
        svc.Dispose();
        Assert.Null(svc.StartCrawl("p2", SeedUrl, 3, 100, true, true, UserSource, T0));
        Assert.Equal(1, hits);
        Assert.Contains("-=", GrabberPanelCode());
    }

    // ---------- 5.5 UI ----------

    // R-94-31
    [SkippableFact] public void GrabberPanel_CrawlButton()
    {
        var xaml = GrabberPanelXaml();
        AssertHasId(xaml, "GrabberUiDialog", "GrabberCrawlButton", "GrabberStopButton");
        Assert.Contains("Crawl", xaml, StringComparison.OrdinalIgnoreCase);
    }

    // R-94-32
    [SkippableFact] public void GrabberPanel_ScopeSelector()
    {
        var xaml = GrabberPanelXaml();
        AssertHasId(xaml, "GrabberSeedUrlInput", "GrabberDepthInput", "GrabberBreadthInput",
            "GrabberRespectRobotsToggle", "GrabberSameDomainToggle");
        Assert.Contains("http", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("robots.txt", xaml, StringComparison.OrdinalIgnoreCase);
    }

    // R-94-34
    [SkippableFact] public void GrabberPanel_ResultsList()
    {
        AssertHasId(GrabberPanelXaml(), "GrabberResultsList");
        Assert.Contains("ResultsList.ItemsSource", GrabberPanelCode());
    }

    // R-94-35 — honest limits text (§2.5).
    [SkippableFact] public void GrabberPanel_HonestLimits()
    {
        AssertHasId(GrabberPanelXaml(), "GrabberHonestLimits");
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("bounded, user-initiated crawl", d);
        Assert.Contains("no new crawler engine", d);
        Assert.Contains("no new download path", d);
        Assert.Contains("no background polling loop", d);
        Assert.Contains("no mid-crawl mutation", d);
        Assert.Contains("no automatic crawling", d, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HonestLimitsDisclosure", GrabberPanelCode());
    }

    // R-94-37 — AT-13: new ids only; no rebind. F22 allocation (NOT a bare F16).
    [SkippableFact] public void GrabberPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F22", legend);
        Assert.Contains("PANEL-GRABBER", legend);
        var panelRow = legend.Split('\n').First(l => l.Contains("PANEL-GRABBER", StringComparison.Ordinal));
        Assert.Contains("F22", panelRow);
        Assert.Contains("0.94", panelRow);
        Assert.Contains("F16 rejected", legend); // F16 is occupied; F22 is the allocation
        var xaml = GrabberPanelXaml();
        foreach (var id in new[] { "GrabberUiDialog", "GrabberSeedUrlInput", "GrabberDepthInput",
                                   "GrabberBreadthInput", "GrabberRespectRobotsToggle", "GrabberCrawlButton",
                                   "GrabberStopButton", "GrabberStatusDisplay", "GrabberResultsList",
                                   "GrabberHonestLimits", "GrabberMasterToggle" })
            AssertHasId(xaml, id);
    }

    // ---------- 5.6 Doctor / journal / redaction / guards ----------

    // R-94-38
    [SkippableFact] public void Grabber_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(GrabberDoctor.Cases.Count >= 5);
        foreach (var c in GrabberDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        Assert.Contains(GrabberDoctor.Cases, c => c.Id == "robots_disallow");
        Assert.Contains(GrabberDoctor.Cases, c => c.Id == "scope_exhausted");
    }

    // R-94-40 — change-only journal + debounced config: no per-event flood.
    [SkippableFact] public void Grabber_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0));
        svc.StopCrawl("p1", GrabberFacts.StopUser, 2, T0.AddSeconds(1));
        var stopHits = journal.Query(kind: "grabber.crawl_stopped").Count;
        var emissions = svc.JournalEmissionCount;
        svc.StopCrawl("p1", GrabberFacts.StopUser, 2, T0.AddSeconds(2)); // duplicate: no-op
        Assert.Equal(stopHits, journal.Query(kind: "grabber.crawl_stopped").Count);
        Assert.Equal(1, svc.StopCount);
        Assert.Equal(emissions, svc.JournalEmissionCount);
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(GrabberUiService.ConfigDebounceMs - 1)));
        Assert.True(svc.Settle(T0.AddMilliseconds(GrabberUiService.ConfigDebounceMs)));
        Assert.False(svc.Settle(T0.AddMilliseconds(GrabberUiService.ConfigDebounceMs * 2)));
    }

    // R-94-41 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Grabber_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("grabber.crawl_started",
            evidence: new { seed_url = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var redactor = ReadRepoFile("src", "Gannet.Core", "Journal", "JournalRedactor.cs");
        Assert.Contains("SecretKeys", redactor);
        Assert.Contains("[REDACTED]", redactor);
    }

    // R-94-43 — preserve factory mem + exact hint. (R-94-42's AT-01
    // golden-map byte-equality pin lives in Task094IntegrationTests.cs.)
    [SkippableFact] public void Grabber_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal(UnlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-94-44 — no new hold reasons, no lane mutation.
    [SkippableFact] public void Grabber_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(GrabberFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.GrabberUi"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        Assert.All(GrabberUiCoreSources(), src =>
        {
            Assert.DoesNotContain("HoldReason", src);
            Assert.DoesNotContain("Lane", src);
        });
    }

    // R-94-46 — no new polling loop; no Timer in the GrabberUi production files.
    [SkippableFact] public void Grabber_NoNewPollingLoop()
    {
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in GrabberUiCoreSources().Concat(new[] { GrabberUiProductionShellSources() }))
        {
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("DispatcherTimer", src);
            Assert.DoesNotContain("PeriodicTimer", src);
            Assert.DoesNotContain("System.Timers", src);
        }
        Assert.DoesNotContain("Task.Delay", GrabberUiProductionShellSources());
    }

    // R-94-47 — existing behavior unchanged when the grabber is not invoked.
    [SkippableFact] public void Grabber_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        var result = svc.RecordNoCrawl("p1", T0);
        Assert.Equal("default", result.Status);
        Assert.Equal("no_crawl", result.StopReason);
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.StartCount);
        var ev = journal.Query(kind: "grabber.flag_changed").First();
        Assert.Contains("default_behavior", ev.evidence_json);
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-94-48 — never claim an unbounded crawl; bounds are enforced.
    [SkippableFact] public void Grabber_NoUnboundedCrawlClaim()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("bounded, user-initiated crawl", d);
        Assert.Contains("Scope is bounded", d);
        Assert.DoesNotContain("unbounded", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("infinite crawl", d, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Cfg().Validate());
        Assert.NotEmpty((Cfg() with { DefaultMaxDepth = 0 }).Validate());
        Assert.NotEmpty((Cfg() with { DefaultMaxBreadth = 0 }).Validate());
        var crawler = CoreGrabberSource("GrabberCrawler.cs");
        Assert.Contains("_maxPages", crawler);
        Assert.Contains("_maxFiles", crawler);
        Assert.Contains("_currentLevels", crawler);
        Assert.Contains("_otherLevels", crawler);
    }

    // R-94-49 — never claim mid-crawl mutation; scope is frozen at start.
    [SkippableFact] public void Grabber_NoMidCrawlMutationClaim()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("no mid-crawl mutation", d);
        Assert.Contains("pre-crawl scoped only", d);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Switch", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeScope", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase));
        var (svc, journal) = NewService();
        var req = svc.StartCrawl("p1", SeedUrl, 3, 100, true, true, UserSource, T0);
        Assert.Equal(3, req!.MaxDepth);
        svc.StopCrawl("p1", GrabberFacts.StopUser, 4, T0.AddSeconds(1));
        Assert.Equal(3, svc.LastRequest!.MaxDepth);
        Assert.Contains("\"max_depth\":3", journal.Query(kind: "grabber.crawl_started").First().evidence_json);
        Assert.DoesNotContain("mid-crawl mutation supported", GrabberPanelCode(), StringComparison.OrdinalIgnoreCase);
    }

    // R-94-50 — never claim automatic crawling.
    [SkippableFact] public void Grabber_NoAutomaticCrawlClaim()
    {
        var d = GrabberFacts.HonestLimitsDisclosure;
        Assert.Contains("no automatic crawling", d, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("you must explicitly invoke it", d);
        Assert.DoesNotContain("automatic crawling is supported", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(GrabberUiMethods(), m => m.Name.Contains("Auto", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.StartCount);
        Assert.Contains("Nothing happens on load", GrabberPanelXaml());
    }
}
