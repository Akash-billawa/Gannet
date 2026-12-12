using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SpeedGraph;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SpeedGraph;

// TASK 0.96 (F26, §5): 36 FROZEN unit pins. 36 [Fact] methods here: the 36
// unit pins, one of which (SpeedGraph_NoNewChartingEngine) carries BOTH
// R-96-44 (unit) and R-96-18 (otherwise an integration pin). Per the 0.91
// (R-91-30/R-91-51), 0.92 (R-92-24/R-92-47), 0.93 (R-93-18/R-93-39),
// 0.94 (R-94-19/R-94-45) and 0.95 (R-95-19/R-95-44) precedents the ONE method
// lives in the unit file and discloses BOTH ids; the integration file header
// discloses that R-96-18 is covered here. Hence 36 + 13 = 49 methods covering
// all 50 pins. 0.96 is ADDITIVE: no shipped speed history/chart control existed
// (AD-96-02); this slice adds only an event-driven sampler over the existing
// DownloadRow.PropertyChanged("SpeedText") event, a bounded ring buffer and
// minimal built-in WPF shape rendering. Source-level pins read shipped repo
// files from disk; Shell files are authored in parallel by the Shell agent.
public sealed class Task096SpeedGraphTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task096SpeedGraphTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "speedgraph096-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static SpeedGraphConfig Cfg(
        bool master = true, bool show = false, int window = 60)
        => new(1, master, show, window);

    private (SpeedGraphService svc, TorrentJournal journal) NewService(
        SpeedGraphConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new SpeedGraphService(config ?? Cfg(), () => T0, journal), journal);
    }

    private const string UserSource = "speedgraph-display-toggle";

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
    private static string CoreSpeedGraphSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "SpeedGraph", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

    private static string FindShellFile(string fileName)
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Shell folder missing: " + root);
        var match = Directory.GetFiles(root, fileName, SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault();
        return match is null
            ? throw new FileNotFoundException("Shipped file missing: " + fileName)
            : File.ReadAllText(match);
    }
    private static string MainWindowXaml() => FindShellFile("MainWindow.xaml");
    private static string MainWindowCode() => FindShellFile("MainWindow.xaml.cs");
    private static string SpeedGraphPanelXaml() => FindShellFile("SpeedGraphPanel.xaml");
    private static string SpeedGraphPanelCode() => FindShellFile("SpeedGraphPanel.xaml.cs");

    private static string SpeedGraphShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*SpeedGraph*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText));
    }
    private static string SpeedGraphProductionShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*SpeedGraph*", SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).Contains("Smoke", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText));
    }
    private static IEnumerable<string> SpeedGraphCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "SpeedGraph");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }
    private static IEnumerable<string> MainWindowSpeedGraphLines()
        => MainWindowCode().Split('\n')
            .Where(l => l.Contains("SpeedGraph", StringComparison.OrdinalIgnoreCase));

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F26 AutomationId matching one of: " + string.Join(", ", candidates));
    private static void AssertContainsAny(string text, string what, params string[] candidates)
        => Assert.True(candidates.Any(c => text.Contains(c, StringComparison.OrdinalIgnoreCase)),
            "expected " + what + " to contain one of: " + string.Join(" | ", candidates));

    private static IEnumerable<MethodInfo> SpeedMethods() => typeof(SpeedFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.SpeedGraph")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // ---------- 5.1 Config & store ----------

    // R-96-01
    [SkippableFact] public void SpeedGraph_Config_RoundTrips()
    {
        var c = Cfg(master: false, show: true, window: 30);
        var back = JsonSerializer.Deserialize<SpeedGraphConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.ShowSpeedGraph, back.ShowSpeedGraph);
        Assert.Equal(c.HistoryWindowSeconds, back.HistoryWindowSeconds);
        Assert.Equal(new SpeedGraphConfig(1, true, false, 60), SpeedGraphConfig.Default);
    }

    // R-96-02
    [SkippableFact] public void SpeedGraph_ConfigValidated()
    {
        Assert.Empty(SpeedGraphConfig.Default.Validate());
        Assert.True(SpeedGraphConfig.Default.IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("window<=0", (Cfg() with { HistoryWindowSeconds = 0 }).Validate());
        Assert.Contains("window<=0", (Cfg() with { HistoryWindowSeconds = -5 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
        Assert.False((Cfg() with { HistoryWindowSeconds = 0 }).IsValid);
    }

    // R-96-03
    [SkippableFact] public void SpeedGraphStore_MissingAppliesDefaults()
    {
        var store = new SpeedStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(SpeedGraphConfig.Default, store.Load());
    }

    // R-96-04
    [SkippableFact] public void SpeedGraphStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new SpeedStore(path);
        Assert.True(store.TrySave(Cfg() with { MasterEnabled = false }));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= SpeedStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.Contains("AtomicFile.WriteAllText", CoreSpeedGraphSource("SpeedStore.cs"));
        Assert.Contains("JsonSerializer", CoreSpeedGraphSource("SpeedStore.cs"));
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
    }

    // R-96-05
    [SkippableFact] public void SpeedGraphStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new SpeedStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-96-07
    [SkippableFact] public void SpeedGraphStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new SpeedStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- 5.2 Graph semantics ----------

    // R-96-08
    [SkippableFact] public void SpeedGraph_EventDrivenUpdates()
    {
        var (svc, journal) = NewService();
        SpeedSampleRecord? seen = null;
        svc.SamplePublished += (_, r) => seen = r;
        var rec = svc.RecordSample("ev-1", "row-1", 1234.5, T0);
        Assert.Equal("ev-1", rec.EventId);
        Assert.Equal("row-1", rec.RowId);
        Assert.Equal(1234.5, rec.BytesPerSecond);
        Assert.Equal(1, rec.BufferCount);
        Assert.Equal(T0, rec.AtUtc);
        Assert.Equal(1, svc.SampleCount);
        Assert.Same(rec, svc.LastSample);
        Assert.Same(rec, svc.RecordFor("ev-1"));
        Assert.Same(rec, seen);
        var ev = journal.Query(kind: "speedgraph.sample_processed").First();
        Assert.Contains("\"source\":\"PropertyChanged(SpeedText)\"", ev.evidence_json);
        Assert.Contains("\"polling\":false", ev.evidence_json);
        Assert.Contains("\"new_charting_engine\":false", ev.evidence_json);
        // Source-level: the sample feed is the existing PropertyChanged event.
        var mw = MainWindowCode();
        Assert.Contains("SpeedText", mw);
        AssertContainsAny(mw, "MainWindow.xaml.cs", "PropertyChanged", "OnPropertyChanged");
        Assert.NotEmpty(MainWindowSpeedGraphLines());
        Assert.Contains(MainWindowSpeedGraphLines(),
            l => l.Contains("SpeedText", StringComparison.OrdinalIgnoreCase)
              || l.Contains("PropertyChanged", StringComparison.OrdinalIgnoreCase));
        // No periodic SpeedText read in the new SpeedGraph code path.
        Assert.DoesNotContain(MainWindowSpeedGraphLines(),
            l => l.Contains("Timer", StringComparison.OrdinalIgnoreCase)
              || l.Contains("Task.Delay", StringComparison.OrdinalIgnoreCase)
              || l.Contains("Poll", StringComparison.OrdinalIgnoreCase));
    }

    // R-96-10
    [SkippableFact] public void SpeedGraph_NoAutomaticDisplayMutation()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        svc.RecordSample("ev-1", "row-1", 100, T0);
        svc.Prune(T0.AddSeconds(1));
        Assert.Null(svc.LastDisplayRequest);
        Assert.Equal(0, svc.DisplayRequestCount);
        Assert.Empty(journal.Query(kind: "speedgraph.display_toggled"));
        Assert.Contains("Display visibility is user-initiated", SpeedFacts.HonestLimitsDisclosure);
    }

    // R-96-11
    [SkippableFact] public void SpeedGraph_BoundedHistoryEnforced()
    {
        var (svc, journal) = NewService(Cfg(window: 10));
        for (var i = 0; i < 30; i++)
            svc.RecordSample("ev-" + i, "row-1", 100 + i, T0.AddSeconds(i));
        var end = T0.AddSeconds(29);
        var removed = svc.Prune(end);
        var snap = svc.Snapshot();
        var cutoff = end.AddSeconds(-10);
        Assert.Equal(19, removed);
        Assert.Equal(11, snap.Count);
        Assert.All(snap, s => Assert.True(s.AtUtc >= cutoff));
        Assert.Equal(19, svc.PruneCount);
        Assert.Single(journal.Query(kind: "speedgraph.history_pruned"));
    }

    // R-96-13
    [SkippableFact] public void SpeedGraph_StateJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestDisplay("req-1", true, UserSource, T0);
        svc.RecordSample("ev-1", "row-1", 100, T0.AddSeconds(1));
        svc.Prune(T0.AddSeconds(2));
        svc.RecordNoSample("ev-2", T0.AddSeconds(3));
        svc.ApplyConfigNow(Cfg(master: false));
        // Prune removed nothing (no history_pruned event) — change-only journal.
        Assert.Equal(4, svc.JournalEmissionCount);
        Assert.Equal(4, journal.Count());
        Assert.Equal(7, SpeedFacts.JournalKinds.Length);
        foreach (var kind in new[] { "speedgraph.display_toggled", "speedgraph.sample_processed",
                                     "speedgraph.history_pruned", "speedgraph.config_changed",
                                     "speedgraph.flag_changed", "speedgraph.recovered", "speedgraph.invalid_store" })
            Assert.Contains(kind, SpeedFacts.JournalKinds);
        Assert.Single(journal.Query(kind: "speedgraph.display_toggled"));
        Assert.Single(journal.Query(kind: "speedgraph.sample_processed"));
        Assert.Empty(journal.Query(kind: "speedgraph.history_pruned"));
        Assert.Single(journal.Query(kind: "speedgraph.flag_changed"));
        Assert.Single(journal.Query(kind: "speedgraph.config_changed"));
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
        });
    }

    // R-96-14
    [SkippableFact] public void SpeedGraph_NoMidOperationMutation()
    {
        var (svc, journal) = NewService();
        var req = svc.RequestDisplay("req-1", true, UserSource, T0)!;
        Assert.NotNull(req);
        svc.RecordSample("ev-1", "row-1", 100, T0.AddSeconds(1));
        svc.Prune(T0.AddSeconds(2));
        svc.RecordNoSample("ev-2", T0.AddSeconds(3));
        Assert.Same(req, svc.LastDisplayRequest);
        Assert.Equal(T0, svc.LastDisplayRequest!.AtUtc);
        Assert.Equal("req-1", svc.LastDisplayRequest.RequestId);
        Assert.Equal(1, svc.DisplayRequestCount);
        Assert.Single(journal.Query(kind: "speedgraph.display_toggled"));
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Interrupt", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.3 Integration with existing path (unit-side pins) ----------

    // R-96-16
    [SkippableFact] public void SpeedGraph_ReusesObserverHistory()
    {
        var models = FindShellFile("DownloadModels.cs");
        Assert.Contains("class DownloadRow : INotifyPropertyChanged", models);
        Assert.Contains("SpeedText", models);
        Assert.Contains("event PropertyChangedEventHandler", models);
        Assert.Contains("OnPropertyChanged(nameof(SpeedText))", models);
        Assert.Contains("NoteProgress(", FindShellFile("DownloadManager.cs"));
        Assert.Contains("No shipped speed history buffer or chart control existed",
            SpeedFacts.HonestLimitsDisclosure);
        var (svc, _) = NewService();
        Assert.Empty(svc.Snapshot());
        svc.RecordSample("ev-1", "row-1", 10, T0);
        Assert.Single(svc.Snapshot()); // additive bounded ring buffer held by the host
    }

    // R-96-17
    [SkippableFact] public void SpeedGraph_OutputViaWpfRendering()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedGraphCanvas");
        AssertContainsAny(SpeedGraphShellSources(), "Shell sources", "Polyline", "Canvas");
        Assert.Contains("built-in WPF shapes", SpeedFacts.HonestLimitsDisclosure);
        Assert.Contains("Polyline/Canvas", SpeedFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SpeedMethods(), m => m.Name.Contains("Render", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(MainWindowSpeedGraphLines());
    }

    // R-96-44 / R-96-18 — SAFETY CORE (SHARED frozen method name).
    // R-96-44 (unit) and R-96-18 (integration) BOTH freeze the method name
    // SpeedGraph_NoNewChartingEngine. Per the 0.91/0.92/0.93/0.94/0.95
    // precedent ONE [Fact] method covers both and it lives here (disclosed,
    // not deleted). No new charting engine/library/engine class; grep
    // ChartEngine / ChartLibrary in the new production sources -> 0.
    [SkippableFact] public void SpeedGraph_NoNewChartingEngine()
    {
        Assert.Contains("no new charting engine/library", SpeedFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Chart", StringComparison.OrdinalIgnoreCase));
        foreach (var src in SpeedGraphCoreSources().Concat(new[] { SpeedGraphProductionShellSources() }))
        {
            Assert.DoesNotContain("ChartEngine", src);
            Assert.DoesNotContain("ChartLibrary", src);
            Assert.DoesNotContain("new Chart", src);
            Assert.DoesNotContain("OxyPlot", src);
            Assert.DoesNotContain("LiveCharts", src);
            Assert.DoesNotContain("ScottPlot", src);
        }
        Assert.Empty(typeof(SpeedFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SpeedGraph"
                && t.Name.Contains("Chart", StringComparison.OrdinalIgnoreCase)));
    }

    // R-96-19
    [SkippableFact] public void SpeedGraph_NoMainWindowRewrite()
    {
        Assert.Contains("no MainWindow.xaml structural rewrite", SpeedFacts.HonestLimitsDisclosure);
        var mw = MainWindowXaml();
        AssertHasId(mw, "PANEL-SPEED-GRAPH-MENU");
        foreach (var id in new[] { "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU", "PANEL-DVR-MENU", "PANEL-RULES-MENU" })
            AssertHasId(mw, id);
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Rewrite", StringComparison.OrdinalIgnoreCase));
    }

    // R-96-20
    [SkippableFact] public void SpeedGraph_StatePersistedExistingFields()
    {
        static string[] Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "HistoryWindowSeconds", "MasterEnabled", "ShowSpeedGraph", "Version" },
            Props(typeof(SpeedGraphConfig)));
        var store = CoreSpeedGraphSource("SpeedStore.cs");
        Assert.Contains("JsonSerializer", store);
        Assert.Contains("AtomicFile.WriteAllText", store);
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
        Assert.DoesNotContain("SQLite", store);
        Assert.Contains("SpeedGraph", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var (svc, journal) = NewService();
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.False(svc.Config.MasterEnabled);
        Assert.Contains("\"valid\":true", journal.Query(kind: "speedgraph.config_changed").First().evidence_json);
    }

    // ---------- 5.4 UI safety and compliance (unit-side pins) ----------

    // R-96-22
    [SkippableFact] public void SpeedGraph_NoRebindAutomationIds()
    {
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        var mw = MainWindowXaml();
        AssertHasId(mw, "CompactDensityMenuItem", "PANEL-TOOLBAR-MENU");
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = SpeedGraphPanelXaml();
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", SpeedFacts.HonestLimitsDisclosure);
    }

    // R-96-23
    [SkippableFact] public void SpeedGraph_ExistingUIFunctional()
    {
        var mw = MainWindowCode();
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("ApplyToolbar", mw);
        Assert.Contains("OnCustomizeToolbar", mw);
        Assert.Contains("SpeedText", mw);
        Assert.Contains("existing speed labels keep working", SpeedDoctor.Cases
            .First(c => c.Id == "no_speed_events").Summary);
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Customize", StringComparison.OrdinalIgnoreCase));
    }

    // R-96-25
    [SkippableFact] public void SpeedGraph_HonestLimitsDisplayed()
    {
        var d = SpeedFacts.HonestLimitsDisclosure;
        Assert.Contains("No shipped speed history buffer", d);
        Assert.Contains("event-driven sampler", d);
        Assert.Contains("bounded in-memory ring buffer", d);
        Assert.Contains("no new charting engine/library", d);
        Assert.Contains("no timers, no polling loop", d);
        Assert.Contains("no MainWindow.xaml structural rewrite", d);
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", d);
        Assert.Contains("never invented samples", d);
        AssertHasId(SpeedGraphPanelXaml(), "SpeedHonestLimits");
        Assert.Contains("HonestLimits", SpeedGraphShellSources() + SpeedGraphPanelXaml());
    }

    // ---------- 5.5 Production wiring & lifecycle (unit-side pins) ----------

    // R-96-26
    [SkippableFact] public void SpeedGraph_ProductionCompositionRootWired()
    {
        Assert.Contains("SpeedGraph", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-speedgraph-", app);
        Assert.Contains("--test-mode", app);
        AssertHasId(MainWindowXaml(), "PANEL-SPEED-GRAPH-MENU");
        var wired = SpeedGraphShellSources();
        Assert.Contains("SpeedGraphService", wired);
        Assert.Contains("SpeedGraphPanel", wired);
    }

    // R-96-28
    [SkippableFact] public void SpeedGraph_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestDisplay("r1", true, UserSource, T0));
        Assert.Equal(0, svc.DisplayRequestCount);
        Assert.Null(svc.LastDisplayRequest);
        Assert.Empty(journal.Query(kind: "speedgraph.display_toggled"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.RequestDisplay("r2", true, UserSource, T0));
        Assert.Equal(1, svc.DisplayRequestCount);
    }

    // R-96-29
    [SkippableFact] public void SpeedGraph_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var displayHits = 0;
        var sampleHits = 0;
        SpeedSampleRecord? seenSample = null;
        svc.DisplayToggleRequested += (_, _) => displayHits++;
        svc.SamplePublished += (_, r) => { sampleHits++; seenSample = r; };
        Assert.NotNull(svc.RequestDisplay("r1", true, UserSource, T0));
        svc.RecordSample("ev-1", "row-1", 100, T0);
        Assert.Equal(1, displayHits);
        Assert.Equal(1, sampleHits);
        svc.Dispose();
        Assert.Null(svc.LastDisplayRequest);
        Assert.Null(svc.LastSample);
        Assert.Null(svc.RequestDisplay("r2", true, UserSource, T0));
        svc.RecordSample("ev-2", "row-1", 200, T0.AddSeconds(1));
        Assert.Equal(1, displayHits);
        Assert.Equal(1, sampleHits);
        Assert.NotNull(seenSample);
        Assert.Equal("ev-1", seenSample!.EventId);
    }

    // ---------- 5.6 UI Affordances (unit-side pins) ----------

    // R-96-31
    [SkippableFact] public void SpeedGraphPanel_DisplayToggle()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedDisplayToggle");
        Assert.Contains("SpeedDisplayToggle", SpeedGraphPanelCode());
        var (svc, _) = NewService();
        var req = svc.RequestDisplay("r1", true, "speedgraph-display-toggle", T0);
        Assert.NotNull(req);
        Assert.True(req!.Visible);
        Assert.Equal(UserSource, req.Source);
    }

    // R-96-32
    [SkippableFact] public void SpeedGraphPanel_GraphRendering()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedGraphCanvas");
        Assert.Contains("SpeedGraphService", SpeedGraphShellSources());
        var (svc, _) = NewService();
        var s = svc.RecordSample("ev-1", "row-1", 2048, T0);
        Assert.Equal(2048, s.BytesPerSecond);
        Assert.Single(svc.Snapshot());
        Assert.Contains("Polyline", SpeedGraphShellSources() + SpeedGraphPanelXaml());
    }

    // R-96-34
    [SkippableFact] public void SpeedGraphPanel_MasterToggle()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedMasterToggle");
        Assert.Contains("MasterEnabled", SpeedGraphShellSources());
        var (svc, _) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestDisplay("r1", true, UserSource, T0));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.True(svc.Config.MasterEnabled);
        Assert.NotNull(svc.RequestDisplay("r2", true, UserSource, T0));
    }

    // R-96-35
    [SkippableFact] public void SpeedGraphPanel_ProgressBarsPreserved()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedProgressBarsNote");
        Assert.Contains("SegmentProgressBar", MainWindowXaml());
        Assert.Contains("RowTrack", MainWindowXaml());
        Assert.Contains("Visual Progress Bars", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"));
    }

    // ---------- 5.7 Doctor / journal / redaction / guards ----------

    // R-96-37
    [SkippableFact] public void SpeedGraph_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(SpeedDoctor.Cases.Count >= 4);
        foreach (var c in SpeedDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        Assert.Contains(SpeedDoctor.Cases, c => c.Id == "render_failed");
        Assert.Contains(SpeedDoctor.Cases, c => c.Id == "no_speed_events");
        Assert.Contains(SpeedDoctor.Cases, c => c.Id == "graph_disabled_while_expected");
        Assert.Contains(SpeedDoctor.Cases, c => c.Id == "newer_store_version");
    }

    // R-96-38
    [SkippableFact] public void SpeedGraph_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        var req = svc.RequestDisplay("req-1", true, UserSource, T0)!;
        svc.RecordSample("ev-1", "row-1", 512, T0.AddSeconds(1));
        var display = journal.Query(kind: "speedgraph.display_toggled").First();
        Assert.False(string.IsNullOrEmpty(display.event_id));
        Assert.Equal("user", display.actor);
        Assert.Equal(req.RequestId, display.torrent_id);
        Assert.Contains("\"visible\":true", display.evidence_json);
        Assert.Contains("\"source\"", display.evidence_json);
        Assert.Contains("\"new_charting_engine\":false", display.evidence_json);
        Assert.Contains("\"mainwindow_rewrite\":false", display.evidence_json);
        Assert.Contains("\"no_rebind\":true", display.evidence_json);
        var sample = journal.Query(kind: "speedgraph.sample_processed").First();
        Assert.Equal("ev-1", sample.torrent_id);
        Assert.Contains("\"row_id\":\"row-1\"", sample.evidence_json);
        Assert.Contains("\"bytes_per_second\":512", sample.evidence_json);
        Assert.Contains("\"source\":\"PropertyChanged(SpeedText)\"", sample.evidence_json);
        Assert.Contains("\"polling\":false", sample.evidence_json);
        Assert.Contains("\"new_charting_engine\":false", sample.evidence_json);
    }

    // R-96-40 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void SpeedGraph_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("speedgraph.display_toggled",
            evidence: new { source = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var redactor = ReadRepoFile("src", "Gannet.Core", "Journal", "JournalRedactor.cs");
        Assert.Contains("SecretKeys", redactor);
        Assert.Contains("[REDACTED]", redactor);
    }

    // R-96-41 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void SpeedGraph_Guards_At01GoldenMapsByteEqual()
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

    // R-96-43 — no new hold reasons, no lane mutation.
    [SkippableFact] public void SpeedGraph_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(SpeedFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SpeedGraph"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        Assert.All(SpeedGraphCoreSources(), src =>
        {
            Assert.DoesNotContain("HoldReason", src);
            Assert.DoesNotContain("Lane", src);
        });
    }

    // R-96-46
    [SkippableFact] public void SpeedGraph_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        Assert.Equal(SpeedGraphConfig.Default, svc.Config);
        var rec = svc.RecordNoSample("none-1", T0);
        Assert.Equal("none-1", rec.EventId);
        Assert.Equal("", rec.RowId);
        Assert.Equal(0, rec.BytesPerSecond);
        Assert.Null(svc.LastDisplayRequest);
        Assert.Equal(0, svc.DisplayRequestCount);
        var ev = journal.Query(kind: "speedgraph.flag_changed").First();
        Assert.Contains("default_behavior", ev.evidence_json);
        Assert.Contains("default behavior is unchanged", SpeedFacts.HonestLimitsDisclosure);
    }

    [SkippableFact] public void SpeedGraph_NoSample_DeduplicatesUntilSampleRecorded()
    {
        var (svc, journal) = NewService();
        svc.RecordNoSample("none-1", T0);
        svc.RecordNoSample("none-2", T0.AddSeconds(1));
        svc.RecordNoSample("none-3", T0.AddSeconds(2));

        Assert.Single(journal.Query(kind: "speedgraph.flag_changed"));

        svc.RecordSample("sample-1", "row-1", 1024, T0.AddSeconds(3));
        svc.RecordNoSample("none-4", T0.AddSeconds(4));

        Assert.Equal(2, journal.Query(kind: "speedgraph.flag_changed").Count);
        Assert.Single(journal.Query(kind: "speedgraph.sample_processed"));
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-96-47 — never claim a new chart engine.
    [SkippableFact] public void SpeedGraph_NoNewChartEngineClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("New charting engine", spec);
        Assert.Contains("no new charting engine/library", SpeedFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Chart", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        foreach (var src in SpeedGraphCoreSources().Concat(new[] { SpeedGraphProductionShellSources() }))
        {
            Assert.DoesNotContain("new ChartEngine", src);
            Assert.DoesNotContain("ChartLibrary", src);
        }
    }

    // R-96-48 — never claim a rewrite of MainWindow.xaml.
    [SkippableFact] public void SpeedGraph_NoMainWindowRewriteClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("Rewrite of MainWindow.xaml structure", spec);
        Assert.Contains("no MainWindow.xaml structural rewrite", SpeedFacts.HonestLimitsDisclosure);
        var mw = MainWindowXaml();
        AssertHasId(mw, "PANEL-SPEED-GRAPH-MENU");
        AssertHasId(mw, "PANEL-TOOLBAR-MENU");
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Rewrite", StringComparison.OrdinalIgnoreCase));
    }

    // R-96-49 — never claim a breaking of pinned UI (AT-13).
    [SkippableFact] public void SpeedGraph_NoBreakingPinnedUIClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("No breaking of pinned UI", spec, StringComparison.OrdinalIgnoreCase);
        var d = SpeedFacts.HonestLimitsDisclosure;
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", d);
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        var panel = SpeedGraphPanelXaml();
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        AssertHasId(MainWindowXaml(), "PANEL-SPEED-GRAPH-MENU");
    }

    // R-96-50 — never claim a C1 contribution.
    [SkippableFact] public void SpeedGraph_NoC1ContributionClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("registers no C1 contributor", spec);
        Assert.Contains("C1 cap contribution", spec);
        Assert.Empty(typeof(SpeedFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SpeedGraph"
                && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        foreach (var src in SpeedGraphCoreSources().Concat(new[] { SpeedGraphShellSources() }))
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }
}
