using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.ToolbarResponsive;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.ToolbarResponsive;

// TASK 0.95 (F17, §5): the 14 FROZEN integration pins —
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. The remaining 36 pins are unit
// pins in Task095ResponsiveToolbarTests.cs; R-95-19 and R-95-44 share the one
// frozen method name Toolbar_NoNewLayoutEngine which lives there (0.91-0.94
// precedent). Hence 14 [Fact] methods here + 35 in the unit file = 49 methods
// covering all 50 pins. 0.95 is ADDITIVE over the shipped SizeChanged →
// ToolbarDensityTier → ApplyToolbar path (AD-95-01). Source-level pins read
// shipped repo files from disk; Shell files are authored in parallel.
public sealed class Task095IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task095IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "toolbar095-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static ToolbarResponsiveConfig Cfg(
        bool master = true, ToolbarDensityPreference density = ToolbarDensityPreference.Normal)
        => new(1, master, density);

    private (ToolbarResponsiveService svc, TorrentJournal journal) NewService(
        ToolbarResponsiveConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new ToolbarResponsiveService(config ?? Cfg(), () => T0, journal), journal);
    }

    private const string UserSource = "toolbar-density-toggle";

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
    private static string CoreToolbarSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "ToolbarResponsive", name);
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
    private static string ToolbarPanelXaml() => FindShellFile("ToolbarResponsivePanel.xaml");
    private static string ToolbarPanelCode() => FindShellFile("ToolbarResponsivePanel.xaml.cs");

    private static string ToolbarShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*ToolbarResponsive*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*ToolbarResponsive*.xaml", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(File.ReadAllText));
    }
    private static string ToolbarProductionShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*ToolbarResponsive*.cs", SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).Contains("Smoke", StringComparison.OrdinalIgnoreCase))
            .Concat(Directory.GetFiles(root, "*ToolbarResponsive*.xaml", SearchOption.AllDirectories)
                .Where(p => !Path.GetFileName(p).Contains("Smoke", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(File.ReadAllText));
    }
    private static IEnumerable<string> ToolbarCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "ToolbarResponsive");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }
    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F17 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> ToolbarMethods() => typeof(ToolbarFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.ToolbarResponsive")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // R-95-06
    [SkippableFact] public void Toolbar_InvalidConfigInertNotClamped()
    {
        var (svc, journal) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Equal(0, svc.Config.Version);
        Assert.Null(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0));
        Assert.Equal(0, svc.DensityRequestCount);
        Assert.Null(svc.LastDensityRequest);
        Assert.Empty(journal.Query(kind: "toolbar.density_changed"));
        Assert.NotEmpty(svc.Config.Validate());
    }

    // R-95-09 — ADDITIVE DpiChanged subscription driving the EXISTING path.
    [SkippableFact] public void Toolbar_AdaptsToDpiChanged()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("DpiChanged += OnWindowDpiChanged", mw);
        Assert.Contains("OnWindowDpiChanged", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("DpiChanged WPF event subscription", ToolbarFacts.HonestLimitsDisclosure);
        Assert.Contains("no continuous polling loop", ToolbarFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
        var (svc, journal) = NewService();
        var rec = svc.RecordDpiChanged("dpi-1", 1440, T0);
        Assert.Equal(ToolbarFacts.TriggerDpi, rec.Trigger);
        Assert.Equal(ToolbarFacts.StatusAdapted, rec.Status);
        Assert.Equal(1, svc.DpiCount);
        var ev = journal.Query(kind: "toolbar.dpi_adapted").First();
        Assert.Contains("\"new_layout_engine\":false", ev.evidence_json);
        Assert.Contains("\"polling_loop\":false", ev.evidence_json);
        Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"", ev.evidence_json);
    }

    // R-95-12 — no mid-operation layout mutation: density intent stays frozen.
    [SkippableFact] public void Toolbar_NoMidOperationMutation()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("No mid-operation mutation", spec);
        var (svc, journal) = NewService();
        var req = svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0)!;
        Assert.NotNull(req);
        svc.RecordSizeChanged("size-1", 1280, T0.AddSeconds(1));
        svc.RecordDpiChanged("dpi-1", 1440, T0.AddSeconds(2));
        Assert.Same(req, svc.LastDensityRequest);
        Assert.Equal(T0, svc.LastDensityRequest!.AtUtc);
        Assert.Equal(ToolbarDensityPreference.Compact, svc.LastDensityRequest.RequestedDensity);
        Assert.Equal(1, svc.DensityRequestCount);
        Assert.Single(journal.Query(kind: "toolbar.density_changed"));
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Interrupt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("OnToggleCompactDensity", ShellSource("MainWindow.xaml.cs"));
    }

    // R-95-15 — REUSE assertion: shipped MainWindow toolbar, no reimplementation.
    [SkippableFact] public void Toolbar_ReusesMainWindowToolbar()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("SizeChanged += OnWindowSizeChanged", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("ToolbarDensityTier", mw);
        Assert.Contains("ApplyToolbar", mw);
        Assert.Contains("ToolbarDensityTier", ToolbarFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToolbarMethods(), m => m.Name.Contains("ApplyToolbar", StringComparison.OrdinalIgnoreCase));
        foreach (var src in ToolbarCoreSources().Concat(new[] { ToolbarProductionShellSources() }))
        {
            Assert.DoesNotContain("LayoutEngine", src);
            Assert.DoesNotContain("ToolbarEngine", src);
        }
    }

    // R-95-18 — output is the shipped WPF ApplyToolbar layout, no new engine.
    [SkippableFact] public void Toolbar_OutputViaWpfLayout()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("ApplyToolbar", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("MainWindow handles SizeChanged", ToolbarFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToolbarMethods(), m => m.Name.Contains("Render", StringComparison.OrdinalIgnoreCase));
        var (svc, journal) = NewService();
        svc.RecordSizeChanged("size-1", 1280, T0);
        svc.RecordDpiChanged("dpi-1", 1280, T0.AddSeconds(1));
        foreach (var kind in new[] { "toolbar.size_adapted", "toolbar.dpi_adapted" })
            Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"",
                journal.Query(kind: kind).First().evidence_json);
        Assert.DoesNotContain("new Layout", ToolbarCoreSources().Concat(new[] { ToolbarProductionShellSources() })
            .Aggregate(string.Empty, (a, b) => a + b));
    }

    // R-95-21 — state persists via the existing config fields + shipped store.
    [SkippableFact] public void Toolbar_StatePersistedExistingFields()
    {
        static string[] Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "DefaultDensity", "MasterEnabled", "Version" },
            Props(typeof(ToolbarResponsiveConfig)));
        var store = CoreToolbarSource("ToolbarStore.cs");
        Assert.Contains("JsonSerializer", store);
        Assert.Contains("AtomicFile.WriteAllText", store);
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
        Assert.DoesNotContain("SQLite", store);
        Assert.Contains("ToolbarResponsive", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CompactRowDensity", ShellSource("MainWindow.xaml.cs"));
        var (svc, journal) = NewService();
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.False(svc.Config.MasterEnabled);
        Assert.Contains("\"valid\":true", journal.Query(kind: "toolbar.config_changed").First().evidence_json);
    }

    // R-95-24 — no breaking of pinned UI (AT-13).
    [SkippableFact] public void Toolbar_NoBreakingPinnedUI()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("x:Name=\"CompactDensityMenuItem\"", mw);
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = ToolbarPanelXaml();
        foreach (var id in new[] { "ToolbarResponsiveDialog", "ToolbarDensityToggle", "ToolbarStatusDisplay",
                                   "ToolbarHonestLimits", "ToolbarMasterToggle", "ToolbarCustomizeEntry" })
            AssertHasId(panel, id);
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", ToolbarFacts.HonestLimitsDisclosure);
    }

    // R-95-27 — subscribes to WPF SizeChanged / DpiChanged (event-driven only).
    [SkippableFact] public void Toolbar_SubscribesToWpfEvents()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("SizeChanged += OnWindowSizeChanged", mw);
        Assert.Contains("DpiChanged += OnWindowDpiChanged", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        var (svc, _) = NewService();
        var adaptHits = 0;
        svc.AdaptationPublished += (_, _) => adaptHits++;
        svc.RecordSizeChanged("size-1", 1280, T0);
        svc.RecordDpiChanged("dpi-1", 1440, T0.AddSeconds(1));
        Assert.Equal(2, adaptHits);
        Assert.Equal(1, svc.SizeCount);
        Assert.Equal(1, svc.DpiCount);
        Assert.Contains("strictly event-driven", ToolbarFacts.HonestLimitsDisclosure);
    }

    // R-95-30 — drives the existing UI with responsive state.
    [SkippableFact] public void Toolbar_DrivesExistingUI()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("ApplyToolbar", mw);
        Assert.Contains("OnCustomizeToolbar", mw);
        Assert.Contains("calls that existing adaptation path", ToolbarFacts.HonestLimitsDisclosure);
        var wired = ToolbarShellSources();
        Assert.Contains("ToolbarResponsiveService", wired);
        Assert.Contains("ToolbarResponsivePanel", wired);
        var (svc, journal) = NewService();
        svc.RecordDpiChanged("dpi-1", 1280, T0);
        Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"",
            journal.Query(kind: "toolbar.dpi_adapted").First().evidence_json);
    }

    // R-95-33 — honest-limits text (§2.5) displayed in the new panel.
    [SkippableFact] public void ToolbarPanel_HonestLimits()
    {
        AssertHasId(ToolbarPanelXaml(), "ToolbarHonestLimits");
        Assert.Contains("HonestLimits", ToolbarPanelXaml());
        var d = ToolbarFacts.HonestLimitsDisclosure;
        Assert.Contains("ALREADY SHIPPED", d);
        Assert.Contains("No new layout engine", d);
        Assert.Contains("no continuous polling loop", d);
        Assert.Contains("no new theme engine", d);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("§2.5 Honest limits", spec);
    }

    // R-95-36 — AT-13: six NEW ids only; no rebind; F17 title-anchoring noted.
    [SkippableFact] public void ToolbarPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Adaptive Responsive Toolbar", legend);
        Assert.Contains("F17", legend);
        var panelRow = legend.Split('\n').First(l => l.Contains("PANEL-TOOLBAR", StringComparison.Ordinal));
        Assert.Contains("F17", panelRow);
        Assert.Contains("0.95", panelRow);
        // F17 title-anchoring note: namespace B F17 = Peer / tracker inspector
        // (0.58) is recorded so the namespace-A F17 is unambiguous.
        Assert.Contains("Peer / tracker inspector", legend);
        Assert.Contains("0.58", legend);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("occupied in namespace B", spec);
        Assert.Contains("title+namespace+task anchored", spec);
        var panel = ToolbarPanelXaml();
        foreach (var id in new[] { "ToolbarResponsiveDialog", "ToolbarDensityToggle", "ToolbarStatusDisplay",
                                   "ToolbarHonestLimits", "ToolbarMasterToggle", "ToolbarCustomizeEntry" })
            AssertHasId(panel, id);
    }

    // R-95-39 — change-only journal + debounced config: no per-event flood.
    [SkippableFact] public void Toolbar_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        // Non-user / invalid sources emit no density event at all.
        Assert.Null(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, "system", T0));
        Assert.Null(svc.RequestDensity("r2", ToolbarDensityPreference.Compact, "auto", T0));
        Assert.Empty(journal.Query(kind: "toolbar.density_changed"));
        var emissions = svc.JournalEmissionCount;
        // Same-config reapply is a no-op (change-only).
        svc.ApplyConfigNow(svc.Config);
        Assert.Equal(emissions, svc.JournalEmissionCount);
        // Debounced config: no publish before the window, one trailing settle.
        var before = svc.JournalEmissionCount;
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(ToolbarResponsiveService.ConfigDebounceMs - 1)));
        Assert.Equal(before, svc.JournalEmissionCount);
        Assert.True(svc.Settle(T0.AddMilliseconds(ToolbarResponsiveService.ConfigDebounceMs)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.Single(journal.Query(kind: "toolbar.config_changed"));
        Assert.False(svc.Settle(T0.AddMilliseconds(ToolbarResponsiveService.ConfigDebounceMs * 2)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.Single(journal.Query(kind: "toolbar.config_changed"));
    }

    // R-95-42 — preserve factory mem + exact hint (AT-01 standing invariants).
    [SkippableFact] public void Toolbar_Guards_FactoryMemAndExactHint()
    {
        const string unlimitedHint =
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";
        Assert.Equal(unlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("AT-01 golden-map", spec);
        Assert.Contains("exact hint", spec);
    }

    // R-95-45 — no new polling loop; event-driven only.
    [SkippableFact] public void Toolbar_NoNewPollingLoop()
    {
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in ToolbarCoreSources().Concat(new[] { ToolbarProductionShellSources() }))
        {
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("DispatcherTimer", src);
            Assert.DoesNotContain("PeriodicTimer", src);
            Assert.DoesNotContain("System.Timers", src);
            Assert.DoesNotContain("Task.Delay", src);
        }
        Assert.Contains("no continuous polling loop", ToolbarFacts.HonestLimitsDisclosure);
        Assert.Contains("No new polling loop", ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md"));
    }
}
