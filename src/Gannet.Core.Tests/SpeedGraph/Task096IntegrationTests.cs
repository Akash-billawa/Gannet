using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SpeedGraph;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SpeedGraph;

// TASK 0.96 (F26, §5): the 14 FROZEN integration pins —
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. R-96-18 shares the frozen
// method name SpeedGraph_NoNewChartingEngine with unit pin R-96-44; per the
// frozen spec (and the 0.91 R-91-30/R-91-51, 0.92 R-92-24/R-92-47, 0.93
// R-93-18/R-93-39, 0.94 R-94-19/R-94-45, 0.95 R-95-19/R-95-44 precedents)
// ONE method covers both, and it lives in Task096SpeedGraphTests.cs. Hence
// 13 [Fact] methods here; all 14 pins are covered (36 unit + 13 = 49 methods
// covering all 50 pins). Source-level pins read shipped repo files from disk;
// Shell files are authored in parallel by the Shell agent.
public sealed class Task096IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task096IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "speedgraph096-int-" + Guid.NewGuid().ToString("N"));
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

    private static IEnumerable<MethodInfo> SpeedMethods() => typeof(SpeedFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.SpeedGraph")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // R-96-06
    [SkippableFact] public void SpeedGraph_InvalidConfigInertNotClamped()
    {
        var (svc, journal) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Equal(0, svc.Config.Version);
        Assert.NotEmpty(svc.Config.Validate());
        Assert.Null(svc.RequestDisplay("r1", true, UserSource, T0));
        Assert.Equal(0, svc.DisplayRequestCount);
        Assert.Null(svc.LastDisplayRequest);
        Assert.Empty(journal.Query(kind: "speedgraph.display_toggled"));
        Assert.Contains(SpeedDoctor.Cases,
            c => c.Id == "graph_disabled_while_expected" && c.Summary.Contains("inert"));
    }

    // R-96-09 — user-initiated display toggle only; real affordance in Shell.
    [SkippableFact] public void SpeedGraph_DisplayUserInitiated()
    {
        var mw = MainWindowCode();
        Assert.Contains("SpeedGraph", mw);
        Assert.NotNull(MainWindowSpeedGraphLines().FirstOrDefault());
        AssertHasId(MainWindowXaml(), "PANEL-SPEED-GRAPH-MENU");
        var (svc, journal) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated(""));
        Assert.Null(svc.RequestDisplay("r1", true, "system", T0));
        Assert.Null(svc.RequestDisplay("r2", true, "auto", T0));
        Assert.Null(svc.RequestDisplay("r3", true, "   ", T0));
        var req = svc.RequestDisplay("r4", true, UserSource, T0)!;
        Assert.NotNull(req);
        Assert.Equal(UserSource, req.Source);
        Assert.Single(journal.Query(kind: "speedgraph.display_toggled"));
        Assert.Contains("\"source\":\"" + UserSource + "\"",
            journal.Query(kind: "speedgraph.display_toggled").First().evidence_json);
    }

    // R-96-12 — older samples discarded beyond the window; journal the prune.
    [SkippableFact] public void SpeedGraph_OlderSamplesDiscarded()
    {
        var (svc, journal) = NewService(Cfg(window: 10));
        for (var i = 0; i < 5; i++)
            svc.RecordSample("ev-" + i, "row-1", 100 + i, T0.AddSeconds(i));
        Assert.Equal(5, svc.SampleCount);
        var removed = svc.Prune(T0.AddSeconds(100));
        Assert.Equal(5, removed);
        Assert.Equal(0, svc.SampleCount);
        Assert.Empty(svc.Snapshot());
        Assert.Equal(5, svc.PruneCount);
        var ev = journal.Query(kind: "speedgraph.history_pruned").First();
        Assert.Contains("\"removed\":5", ev.evidence_json);
        Assert.Contains("\"retained\":0", ev.evidence_json);
        Assert.Contains("\"window_seconds\":10", ev.evidence_json);
    }

    // R-96-15 — reuse of the shipped speed labels / progress bars.
    [SkippableFact] public void SpeedGraph_ReusesExistingLabels()
    {
        var mw = MainWindowCode();
        Assert.Contains("SpeedText", mw);
        Assert.Contains("nameof(DownloadRow.SpeedText)", mw);
        Assert.Contains("SegmentProgressBar", MainWindowXaml());
        Assert.Contains("RowTrack", MainWindowXaml());
        Assert.Contains("existing speed labels keep working", SpeedDoctor.Cases
            .First(c => c.Id == "no_speed_events").Summary);
        Assert.Contains("drives the existing MainWindow speed labels/progress bars",
            ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md"));
        Assert.Contains("existing pipeline reports via SpeedText", SpeedFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Label", StringComparison.OrdinalIgnoreCase));
    }

    // R-96-21 — graph reflects only what the existing pipeline reports.
    [SkippableFact] public void SpeedGraph_ReflectsPipelineOnly()
    {
        var (svc, journal) = NewService();
        var rec = svc.RecordSample("ev-1", "row-1", 4321, T0);
        Assert.Equal("row-1", rec.RowId);
        Assert.Equal(4321, rec.BytesPerSecond);
        Assert.Equal(4321, svc.Snapshot().Single().BytesPerSecond);
        svc.RecordNoSample("ev-2", T0.AddSeconds(1));
        Assert.Contains("default_behavior",
            journal.Query(kind: "speedgraph.flag_changed").First().evidence_json);
        Assert.Contains("never invented samples", SpeedFacts.HonestLimitsDisclosure);
        Assert.Contains("no fabricated samples", SpeedDoctor.Cases
            .First(c => c.Id == "no_speed_events").Summary);
        Assert.Contains("\"source\":\"PropertyChanged(SpeedText)\"",
            journal.Query(kind: "speedgraph.sample_processed").First().evidence_json);
    }

    // R-96-24 — no breaking of pinned UI (AT-13).
    [SkippableFact] public void SpeedGraph_NoBreakingPinnedUI()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        var mw = MainWindowXaml();
        AssertHasId(mw, "PANEL-TOOLBAR-MENU");
        AssertHasId(mw, "PANEL-GRABBER-MENU");
        AssertHasId(mw, "PANEL-DVR-MENU");
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = SpeedGraphPanelXaml();
        foreach (var id in new[] { "SpeedGraphDialog", "SpeedDisplayToggle", "SpeedGraphCanvas",
                                   "SpeedHonestLimits", "SpeedMasterToggle", "SpeedProgressBarsNote" })
            AssertHasId(panel, id);
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", SpeedFacts.HonestLimitsDisclosure);
    }

    // R-96-27 — subscribes to the existing observer sample event (event-driven).
    [SkippableFact] public void SpeedGraph_SubscribesToObserverEvents()
    {
        var mw = MainWindowCode();
        Assert.Contains("SpeedText", mw);
        Assert.NotNull(MainWindowSpeedGraphLines().FirstOrDefault(l =>
            l.Contains("SpeedText", StringComparison.OrdinalIgnoreCase)
            || l.Contains("PropertyChanged", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(MainWindowSpeedGraphLines(),
            l => l.Contains("Timer", StringComparison.OrdinalIgnoreCase)
              || l.Contains("Task.Delay", StringComparison.OrdinalIgnoreCase)
              || l.Contains("Poll", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        var hits = 0;
        svc.SamplePublished += (_, _) => hits++;
        svc.RecordSample("ev-1", "row-1", 100, T0);
        svc.RecordSample("ev-2", "row-1", 200, T0.AddSeconds(1));
        Assert.Equal(2, hits);
        Assert.Equal(2, svc.SampleCount);
        Assert.Contains("event-driven sampler on the existing", SpeedFacts.HonestLimitsDisclosure);
    }

    // R-96-30 — drives the existing UI with graph state.
    [SkippableFact] public void SpeedGraph_DrivesExistingUI()
    {
        var mw = MainWindowCode();
        Assert.Contains("SpeedText", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("The graph reflects only speed values the existing pipeline reports via SpeedText",
            SpeedFacts.HonestLimitsDisclosure);
        Assert.Contains("drives the existing MainWindow speed labels/progress bars",
            ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md"));
        var wired = SpeedGraphShellSources();
        Assert.Contains("SpeedGraphService", wired);
        Assert.Contains("SpeedGraphPanel", wired);
        AssertHasId(SpeedGraphPanelXaml(), "SpeedGraphCanvas");
        var (svc, journal) = NewService();
        svc.RecordSample("ev-1", "row-1", 100, T0);
        Assert.Contains("\"source\":\"PropertyChanged(SpeedText)\"",
            journal.Query(kind: "speedgraph.sample_processed").First().evidence_json);
    }

    // R-96-33 — honest-limits text (§2.5) displayed in the new panel.
    [SkippableFact] public void SpeedGraphPanel_HonestLimits()
    {
        AssertHasId(SpeedGraphPanelXaml(), "SpeedHonestLimits");
        Assert.Contains("HonestLimits", SpeedGraphPanelXaml());
        var d = SpeedFacts.HonestLimitsDisclosure;
        Assert.Contains("No shipped speed history buffer", d);
        Assert.Contains("no new charting engine/library", d);
        Assert.Contains("no timers, no polling loop", d);
        Assert.Contains("never invented samples", d);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("§2.5 Honest limits", spec);
    }

    // R-96-36 — AT-13: six NEW ids only; no rebind; F26 title-anchoring + F18 collision noted.
    [SkippableFact] public void SpeedGraphPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F26", legend);
        Assert.Contains("Real-Time Speed Graph", legend);
        var panelRow = legend.Split('\n').First(l => l.Contains("PANEL-SPEED-GRAPH", StringComparison.Ordinal));
        Assert.Contains("F26", panelRow);
        Assert.Contains("0.96", panelRow);
        // F18 collision note: namespace A Rules (0.83), namespace B Watch folder (0.59).
        Assert.Contains("F18 | Rules", legend);
        Assert.Contains("F18 | Watch folder", legend);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("namespace A Rules 0.83", spec);
        Assert.Contains("namespace B Watch folder 0.59", spec);
        Assert.Contains("title+namespace+task anchored", spec);
        var panel = SpeedGraphPanelXaml();
        foreach (var id in new[] { "SpeedGraphDialog", "SpeedDisplayToggle", "SpeedGraphCanvas",
                                   "SpeedHonestLimits", "SpeedMasterToggle", "SpeedProgressBarsNote" })
            AssertHasId(panel, id);
    }

    // R-96-39 — change-only journal + debounced config: no per-event flood.
    [SkippableFact] public void SpeedGraph_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        // Non-user / invalid sources emit no display event at all.
        Assert.Null(svc.RequestDisplay("r1", true, "system", T0));
        Assert.Null(svc.RequestDisplay("r2", true, "auto", T0));
        Assert.Null(svc.RequestDisplay("r3", true, "", T0));
        Assert.Empty(journal.Query(kind: "speedgraph.display_toggled"));
        var emissions = svc.JournalEmissionCount;
        // Same-config reapply is a no-op (change-only).
        svc.ApplyConfigNow(svc.Config);
        Assert.Equal(emissions, svc.JournalEmissionCount);
        // Debounced config: no publish before the window, one trailing settle.
        var before = svc.JournalEmissionCount;
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(SpeedGraphService.ConfigDebounceMs - 1)));
        Assert.Equal(before, svc.JournalEmissionCount);
        Assert.True(svc.Settle(T0.AddMilliseconds(SpeedGraphService.ConfigDebounceMs)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.False(svc.Config.MasterEnabled);
        Assert.Single(journal.Query(kind: "speedgraph.config_changed"));
        Assert.False(svc.Settle(T0.AddMilliseconds(SpeedGraphService.ConfigDebounceMs * 2)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.Single(journal.Query(kind: "speedgraph.config_changed"));
    }

    // R-96-42 — preserve factory mem + exact hint (AT-01 standing invariants).
    [SkippableFact] public void SpeedGraph_Guards_FactoryMemAndExactHint()
    {
        const string unlimitedHint =
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";
        Assert.Equal(unlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
        var spec = ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md");
        Assert.Contains("AT-01 golden-map", spec);
        Assert.Contains("exact hint", spec);
    }

    // R-96-45 — no new polling loop; event-driven only.
    [SkippableFact] public void SpeedGraph_NoNewPollingLoop()
    {
        Assert.DoesNotContain(SpeedMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(MainWindowSpeedGraphLines(),
            l => l.Contains("DispatcherTimer", StringComparison.OrdinalIgnoreCase)
              || l.Contains("new Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in SpeedGraphCoreSources().Concat(new[] { SpeedGraphProductionShellSources() }))
        {
            // Comments may SAY "no DispatcherTimer"; the pin forbids adding one.
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("new DispatcherTimer", src);
            Assert.DoesNotContain("DispatcherTimer(", src);
            Assert.DoesNotContain("new PeriodicTimer", src);
            Assert.DoesNotContain("PeriodicTimer(", src);
            Assert.DoesNotContain("System.Timers", src);
            Assert.DoesNotContain("Task.Delay", src);
        }
        Assert.Contains("no timers, no polling loop", SpeedFacts.HonestLimitsDisclosure);
        Assert.Contains("No new polling loop", ReadRepoFile("docs", "specs", "TASK-0.96-SPEC.md"));
    }
}
