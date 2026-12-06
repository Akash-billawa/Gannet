using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.ToolbarResponsive;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.ToolbarResponsive;

// TASK 0.95 (F17, §5): 36 FROZEN unit pins. 35 [Fact] methods here: the 36
// unit pins minus one, because R-95-19 and R-95-44 BOTH freeze the method name
// Toolbar_NoNewLayoutEngine. Per the 0.91 (R-91-30/R-91-51), 0.92
// (R-92-24/R-92-47), 0.93 (R-93-18/R-93-39) and 0.94 (R-94-19/R-94-45)
// precedent ONE method covers both ids and discloses them here; the integration
// file carries the other 14 pins. Hence 35 + 14 = 49 methods covering all 50
// pins. 0.95 is ADDITIVE: size-based responsive toolbar density is already
// shipped (AD-95-01); this slice adds only a DpiChanged WPF subscription, a
// user affordance reusing CompactDensityMenuItem, and honest evidence.
public sealed class Task095ResponsiveToolbarTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task095ResponsiveToolbarTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "toolbar095-unit-" + Guid.NewGuid().ToString("N"));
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

    private const string UserSource = "toolbar-panel";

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

    // ---------- 5.1 Config & store ----------

    // R-95-01
    [SkippableFact] public void Toolbar_Config_RoundTrips()
    {
        var c = Cfg(master: false, density: ToolbarDensityPreference.Compact);
        var back = JsonSerializer.Deserialize<ToolbarResponsiveConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.DefaultDensity, back.DefaultDensity);
        Assert.Equal(ToolbarDensityPreference.Normal, ToolbarResponsiveConfig.Default.DefaultDensity);
        Assert.True(ToolbarResponsiveConfig.Default.MasterEnabled);
    }

    // R-95-02
    [SkippableFact] public void Toolbar_ConfigValidated()
    {
        Assert.Empty(ToolbarResponsiveConfig.Default.Validate());
        Assert.True(ToolbarResponsiveConfig.Default.IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("density_invalid",
            (Cfg() with { DefaultDensity = (ToolbarDensityPreference)99 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
        Assert.False((Cfg() with { DefaultDensity = (ToolbarDensityPreference)(99) }).IsValid);
    }

    // R-95-03
    [SkippableFact] public void ToolbarStore_MissingAppliesDefaults()
    {
        var store = new ToolbarStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(ToolbarResponsiveConfig.Default, store.Load());
    }

    // R-95-04
    [SkippableFact] public void ToolbarStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new ToolbarStore(path);
        Assert.True(store.TrySave(Cfg() with { MasterEnabled = false }));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= ToolbarStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.Contains("AtomicFile.WriteAllText", CoreToolbarSource("ToolbarStore.cs"));
        Assert.Contains("JsonSerializer", CoreToolbarSource("ToolbarStore.cs"));
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
    }

    // R-95-05
    [SkippableFact] public void ToolbarStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new ToolbarStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-95-07
    [SkippableFact] public void ToolbarStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new ToolbarStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- 5.2 Responsive semantics ----------

    // R-95-08
    [SkippableFact] public void Toolbar_AdaptsToSizeChanged()
    {
        var (svc, journal) = NewService();
        ToolbarAdaptationRecord? seen = null;
        svc.AdaptationPublished += (_, r) => seen = r;
        var rec = svc.RecordSizeChanged("size-1", 1280, T0);
        Assert.Equal(ToolbarFacts.TriggerSize, rec.Trigger);
        Assert.Equal(ToolbarFacts.StatusAdapted, rec.Status);
        Assert.Equal(1280, rec.Width);
        Assert.Equal(T0, rec.AtUtc);
        Assert.Equal(1, svc.SizeCount);
        Assert.Same(rec, svc.LastAdaptation);
        Assert.Same(rec, svc.RecordFor("size-1"));
        Assert.Same(rec, seen);
        var ev = journal.Query(kind: "toolbar.size_adapted").First();
        Assert.Contains("\"new_layout_engine\":false", ev.evidence_json);
        Assert.Contains("\"polling_loop\":false", ev.evidence_json);
        Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"", ev.evidence_json);
    }

    // R-95-10
    [SkippableFact] public void Toolbar_DensityUserInitiated()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        Assert.Null(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, "system", T0));
        Assert.Null(svc.RequestDensity("r2", ToolbarDensityPreference.Compact, "auto", T0));
        Assert.Null(svc.RequestDensity("r3", ToolbarDensityPreference.Compact, "", T0));
        Assert.Null(svc.RequestDensity("r4", ToolbarDensityPreference.Compact, "   ", T0));
        ToolbarDensityRequest? seen = null;
        svc.DensityChangeRequested += (_, r) => seen = r;
        var req = svc.RequestDensity("r5", ToolbarDensityPreference.Compact, "toolbar-density-toggle", T0);
        Assert.NotNull(req);
        Assert.Equal("toolbar-density-toggle", req!.Source);
        Assert.Equal(T0, req.AtUtc);
        Assert.Same(req, seen);
        Assert.Same(req, svc.LastDensityRequest);
        Assert.Equal(1, svc.DensityRequestCount);
        var ev = journal.Query(kind: "toolbar.density_changed").First();
        Assert.Contains("\"source\"", ev.evidence_json);
        Assert.Contains("\"new_layout_engine\":false", ev.evidence_json);
    }

    // R-95-11
    [SkippableFact] public void Toolbar_NoAutomaticDensityMutation()
    {
        var (svc, journal) = NewService();
        Assert.True(ToolbarFacts.HonestLimitsDisclosure.Contains(
            "Density changes are user-initiated, never automatically inferred", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Auto", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Infer", StringComparison.OrdinalIgnoreCase));
        Assert.Null(svc.LastDensityRequest);
        Assert.Equal(0, svc.DensityRequestCount);
        svc.RecordSizeChanged("size-1", 1280, T0);
        svc.RecordDpiChanged("dpi-1", 1440, T0.AddSeconds(1));
        Assert.Null(svc.LastDensityRequest);
        Assert.Equal(0, svc.DensityRequestCount);
        Assert.Empty(journal.Query(kind: "toolbar.density_changed"));
        Assert.Contains(ToolbarDoctor.Cases,
            c => c.Id == "dpi_event_unavailable" && c.Summary.Contains("no polling fallback"));
    }

    // R-95-13
    [SkippableFact] public void Toolbar_BoundedAdaptation()
    {
        var d = ToolbarFacts.HonestLimitsDisclosure;
        Assert.Contains("bounded to the existing toolbar capacity", d, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("core icons are preserved", d, StringComparison.OrdinalIgnoreCase);
        var (svc, journal) = NewService();
        for (var i = 0; i < 12; i++)
            svc.RecordSizeChanged("size-" + i, 600 + i * 80, T0.AddMilliseconds(i));
        Assert.Equal(12, svc.SizeCount);
        Assert.Equal(ToolbarFacts.StatusAdapted, svc.LastAdaptation!.Status);
        Assert.Equal(ToolbarDensityPreference.Normal, svc.Config.DefaultDensity);
        Assert.Equal(0, svc.DensityRequestCount);
        Assert.Empty(journal.Query(kind: "toolbar.density_changed"));
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Tier", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
    }

    // R-95-14
    [SkippableFact] public void Toolbar_StateJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0);
        svc.RecordSizeChanged("size-1", 1280, T0.AddSeconds(1));
        svc.RecordDpiChanged("dpi-1", 1280, T0.AddSeconds(2));
        svc.RecordNoChange("none-1", T0.AddSeconds(3));
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.Equal(5, svc.JournalEmissionCount);
        Assert.Equal(5, journal.Count());
        Assert.Equal(7, ToolbarFacts.JournalKinds.Length);
        Assert.Contains("toolbar.density_changed", ToolbarFacts.JournalKinds);
        Assert.Contains("toolbar.size_adapted", ToolbarFacts.JournalKinds);
        Assert.Contains("toolbar.dpi_adapted", ToolbarFacts.JournalKinds);
        Assert.Contains("toolbar.config_changed", ToolbarFacts.JournalKinds);
        Assert.Contains("toolbar.flag_changed", ToolbarFacts.JournalKinds);
        Assert.Single(journal.Query(kind: "toolbar.density_changed"));
        Assert.Single(journal.Query(kind: "toolbar.size_adapted"));
        Assert.Single(journal.Query(kind: "toolbar.dpi_adapted"));
        Assert.Single(journal.Query(kind: "toolbar.flag_changed"));
        Assert.Single(journal.Query(kind: "toolbar.config_changed"));
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
        });
    }

    // ---------- 5.3 Integration with existing path (unit-side pins) ----------

    // R-95-16
    [SkippableFact] public void Toolbar_ReusesCustomizeFlow()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("OnCustomizeToolbar", mw);
        Assert.Contains("QuickToolbarHook", mw);
        Assert.Contains("customize-toolbar", ShellSource("MainWindow.xaml"));
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Customize", StringComparison.OrdinalIgnoreCase));
    }

    // R-95-17
    [SkippableFact] public void Toolbar_ReusesCompactDensityMenuItem()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("OnToggleCompactDensity", mw);
        Assert.Contains("CompactDensityMenuItem", mw);
        Assert.Contains("CompactDensityMenuItem", ShellSource("MainWindow.xaml"));
        Assert.Contains("reusing the existing toggle/store", ToolbarFacts.HonestLimitsDisclosure);
    }

    // R-95-19 / R-95-44 — SAFETY CORE (SHARED frozen method name).
    // R-95-19 and R-95-44 BOTH freeze Toolbar_NoNewLayoutEngine; per the frozen
    // spec and the 0.91/0.92/0.93/0.94 precedents ONE [Fact] method covers
    // both and it lives here (disclosed, not deleted). No new layout engine
    // class; grep for LayoutEngine / ToolbarEngine in the new sources -> 0.
    [SkippableFact] public void Toolbar_NoNewLayoutEngine()
    {
        Assert.Contains("No new layout engine", ToolbarFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        foreach (var src in ToolbarCoreSources().Concat(new[] { ToolbarProductionShellSources() }))
        {
            Assert.DoesNotContain("LayoutEngine", src);
            Assert.DoesNotContain("ToolbarEngine", src);
            Assert.DoesNotContain("new Layout", src);
        }
        Assert.Empty(typeof(ToolbarFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToolbarResponsive"
                && (t.Name.Contains("LayoutEngine", StringComparison.OrdinalIgnoreCase)
                    || t.Name.Contains("ToolbarEngine", StringComparison.OrdinalIgnoreCase))));
    }

    // R-95-20
    [SkippableFact] public void Toolbar_NoMainWindowRewrite()
    {
        Assert.Contains("no rewrite of MainWindow.xaml", ToolbarFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("CompactDensityMenuItem", mw);
        Assert.Contains("customize-toolbar", mw);
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Rewrite", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.4 UI safety and compliance (unit-side pins) ----------

    // R-95-22
    [SkippableFact] public void Toolbar_NoRebindAutomationIds()
    {
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("x:Name=\"CompactDensityMenuItem\"", mw);
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = ToolbarPanelXaml();
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("Tag=\"customize-toolbar\"", panel);
    }

    // R-95-23
    [SkippableFact] public void Toolbar_ExistingCustomizationFunctional()
    {
        var mw = ShellSource("MainWindow.xaml.cs");
        Assert.Contains("OnCustomizeToolbar", mw);
        Assert.Contains("UpdateHeaderResponsiveLayout", mw);
        Assert.Contains("ApplyToolbar", mw);
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Customize", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", ToolbarFacts.HonestLimitsDisclosure);
    }

    // R-95-25
    [SkippableFact] public void Toolbar_HonestLimitsDisplayed()
    {
        var d = ToolbarFacts.HonestLimitsDisclosure;
        Assert.Contains("ALREADY SHIPPED", d);
        Assert.Contains("DpiChanged WPF event subscription", d);
        Assert.Contains("No new layout engine", d);
        Assert.Contains("no rewrite of MainWindow.xaml", d);
        Assert.Contains("no new theme engine", d);
        Assert.Contains("no continuous polling loop", d);
        Assert.Contains("AT-13", d);
        AssertHasId(ToolbarPanelXaml(), "ToolbarHonestLimits");
        Assert.Contains("HonestLimits", ToolbarShellSources() + ToolbarPanelXaml());
    }

    // ---------- 5.5 Production wiring & lifecycle (unit-side pins) ----------

    // R-95-26
    [SkippableFact] public void Toolbar_ProductionCompositionRootWired()
    {
        Assert.Contains("ToolbarResponsive", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-toolbar-", app);
        Assert.Contains("--test-mode", app);
        Assert.Contains("PANEL-TOOLBAR-MENU", ShellSource("MainWindow.xaml"));
        var wired = ToolbarShellSources();
        Assert.Contains("ToolbarResponsiveService", wired);
        Assert.Contains("ToolbarResponsivePanel", wired);
    }

    // R-95-28
    [SkippableFact] public void Toolbar_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0));
        Assert.Equal(0, svc.DensityRequestCount);
        Assert.Null(svc.LastDensityRequest);
        Assert.Empty(journal.Query(kind: "toolbar.density_changed"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.RequestDensity("r2", ToolbarDensityPreference.Compact, UserSource, T0));
        Assert.Equal(1, svc.DensityRequestCount);
    }

    // R-95-29
    [SkippableFact] public void Toolbar_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var densityHits = 0;
        var adaptHits = 0;
        ToolbarAdaptationRecord? seenAdapt = null;
        svc.DensityChangeRequested += (_, _) => densityHits++;
        svc.AdaptationPublished += (_, r) => { adaptHits++; seenAdapt = r; };
        Assert.NotNull(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0));
        svc.RecordSizeChanged("size-1", 1280, T0);
        Assert.Equal(1, densityHits);
        Assert.Equal(1, adaptHits);
        svc.Dispose();
        Assert.Null(svc.LastDensityRequest);
        Assert.Null(svc.LastAdaptation);
        Assert.Null(svc.RequestDensity("r2", ToolbarDensityPreference.Compact, UserSource, T0));
        svc.RecordSizeChanged("size-2", 900, T0.AddSeconds(1));
        Assert.Equal(1, densityHits);
        Assert.Equal(1, adaptHits);
        Assert.NotNull(seenAdapt);
        Assert.Equal("size-1", seenAdapt!.EventId);
    }

    // ---------- 5.6 UI Affordances (unit-side pins) ----------

    // R-95-31
    [SkippableFact] public void ToolbarPanel_DensityToggle()
    {
        AssertHasId(ToolbarPanelXaml(), "ToolbarDensityToggle");
        Assert.Contains("ToolbarDensityToggle", ToolbarPanelCode());
        var (svc, _) = NewService();
        var req = svc.RequestDensity("r1", ToolbarDensityPreference.Compact, "toolbar-density-toggle", T0);
        Assert.NotNull(req);
        Assert.Equal(ToolbarDensityPreference.Compact, req!.RequestedDensity);
    }

    // R-95-32
    [SkippableFact] public void ToolbarPanel_ResponsiveAdaptation()
    {
        AssertHasId(ToolbarPanelXaml(), "ToolbarStatusDisplay");
        Assert.Contains("ToolbarResponsiveService", ToolbarShellSources());
        var (svc, _) = NewService();
        var size = svc.RecordSizeChanged("size-1", 1280, T0);
        var dpi = svc.RecordDpiChanged("dpi-1", 1440, T0.AddSeconds(1));
        Assert.Equal(ToolbarFacts.TriggerSize, size.Trigger);
        Assert.Equal(ToolbarFacts.TriggerDpi, dpi.Trigger);
        Assert.Equal(ToolbarFacts.StatusAdapted, svc.LastAdaptation!.Status);
    }

    // R-95-34
    [SkippableFact] public void ToolbarPanel_MasterToggle()
    {
        AssertHasId(ToolbarPanelXaml(), "ToolbarMasterToggle");
        Assert.Contains("MasterEnabled", ToolbarShellSources());
        var (svc, _) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestDensity("r1", ToolbarDensityPreference.Compact, UserSource, T0));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.True(svc.Config.MasterEnabled);
        Assert.NotNull(svc.RequestDensity("r2", ToolbarDensityPreference.Compact, UserSource, T0));
    }

    // R-95-35
    [SkippableFact] public void ToolbarPanel_CustomizeEntryPreserved()
    {
        AssertHasId(ToolbarPanelXaml(), "ToolbarCustomizeEntry");
        Assert.Contains("customize-toolbar", ShellSource("MainWindow.xaml"));
        Assert.Contains("OnCustomizeToolbar", ShellSource("MainWindow.xaml.cs"));
    }

    // ---------- 5.7 Doctor / journal / redaction / guards ----------

    // R-95-37
    [SkippableFact] public void Toolbar_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(ToolbarDoctor.Cases.Count >= 4);
        foreach (var c in ToolbarDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        Assert.Contains(ToolbarDoctor.Cases, c => c.Id == "adaptation_failed");
        Assert.Contains(ToolbarDoctor.Cases, c => c.Id == "dpi_event_unavailable");
        Assert.Contains(ToolbarDoctor.Cases, c => c.Id == "responsive_disabled_while_expected");
        Assert.Contains(ToolbarDoctor.Cases, c => c.Id == "newer_store_version");
    }

    // R-95-38
    [SkippableFact] public void Toolbar_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        var req = svc.RequestDensity("req-1", ToolbarDensityPreference.Compact, UserSource, T0)!;
        svc.RecordSizeChanged("size-1", 1280, T0.AddSeconds(1));
        svc.RecordDpiChanged("dpi-1", 1440, T0.AddSeconds(2));
        var density = journal.Query(kind: "toolbar.density_changed").First();
        Assert.False(string.IsNullOrEmpty(density.event_id));
        Assert.Equal("user", density.actor);
        Assert.Equal(req.RequestId, density.torrent_id);
        Assert.Contains("\"density\"", density.evidence_json);
        Assert.Contains("\"source\"", density.evidence_json);
        Assert.Contains("\"new_layout_engine\":false", density.evidence_json);
        var size = journal.Query(kind: "toolbar.size_adapted").First();
        Assert.Contains("\"trigger\":\"size\"", size.evidence_json);
        Assert.Contains("\"width\"", size.evidence_json);
        Assert.Contains("\"new_layout_engine\":false", size.evidence_json);
        Assert.Contains("\"polling_loop\":false", size.evidence_json);
        Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"", size.evidence_json);
        var dpi = journal.Query(kind: "toolbar.dpi_adapted").First();
        Assert.Contains("\"trigger\":\"dpi\"", dpi.evidence_json);
        Assert.Contains("\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"", dpi.evidence_json);
    }

    // R-95-40 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Toolbar_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("toolbar.density_changed",
            evidence: new { source = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var redactor = ReadRepoFile("src", "Gannet.Core", "Journal", "JournalRedactor.cs");
        Assert.Contains("SecretKeys", redactor);
        Assert.Contains("[REDACTED]", redactor);
    }

    // R-95-41 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void Toolbar_Guards_At01GoldenMapsByteEqual()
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

    // R-95-43 — no new hold reasons, no lane mutation.
    [SkippableFact] public void Toolbar_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(ToolbarFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToolbarResponsive"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        Assert.All(ToolbarCoreSources(), src =>
        {
            Assert.DoesNotContain("HoldReason", src);
            Assert.DoesNotContain("Lane", src);
        });
    }

    // R-95-46
    [SkippableFact] public void Toolbar_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        Assert.Equal(ToolbarResponsiveConfig.Default, svc.Config);
        var rec = svc.RecordNoChange("none-1", T0);
        Assert.Equal("default", rec.Status);
        Assert.Equal("none", rec.Trigger);
        Assert.Null(svc.LastDensityRequest);
        Assert.Equal(0, svc.DensityRequestCount);
        var ev = journal.Query(kind: "toolbar.flag_changed").First();
        Assert.Contains("default_behavior", ev.evidence_json);
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-95-47 — never claim a new theme engine.
    [SkippableFact] public void Toolbar_NoNewThemeEngineClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("New theme engine", spec);
        Assert.Contains("no new theme engine", ToolbarFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Theme", StringComparison.OrdinalIgnoreCase));
        foreach (var src in ToolbarCoreSources().Concat(new[] { ToolbarProductionShellSources() }))
        {
            Assert.DoesNotContain("new ThemeEngine", src);
            Assert.DoesNotContain("ThemeManager", src);
        }
        Assert.Contains("class ThemeManager", ShellSource("ThemeManager.cs"));
    }

    // R-95-48 — never claim a rewrite of MainWindow.xaml.
    [SkippableFact] public void Toolbar_NoMainWindowRewriteClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("Rewrite of MainWindow.xaml structure", spec);
        Assert.Contains("no rewrite of MainWindow.xaml", ToolbarFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("CompactDensityMenuItem", mw);
        Assert.Contains("customize-toolbar", mw);
        Assert.DoesNotContain(ToolbarMethods(), m =>
            m.Name.Contains("Rewrite", StringComparison.OrdinalIgnoreCase));
    }

    // R-95-49 — never claim a breaking of pinned UI (AT-13).
    [SkippableFact] public void Toolbar_NoBreakingPinnedUIClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("No breaking of pinned UI", spec, StringComparison.OrdinalIgnoreCase);
        var d = ToolbarFacts.HonestLimitsDisclosure;
        Assert.Contains("no rebind of existing AutomationIds (AT-13)", d);
        Assert.Contains("No new layout engine", d);
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CompactDensityMenuItem", ToolbarPanelXaml());
    }

    // R-95-50 — never claim a C1 contribution.
    [SkippableFact] public void Toolbar_NoC1ContributionClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.95-SPEC.md");
        Assert.Contains("registers no C1 contributor", spec);
        Assert.Contains("C1 cap contribution", spec);
        Assert.Empty(typeof(ToolbarFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToolbarResponsive"
                && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        foreach (var src in ToolbarCoreSources().Concat(new[] { ToolbarShellSources() }))
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }
}
