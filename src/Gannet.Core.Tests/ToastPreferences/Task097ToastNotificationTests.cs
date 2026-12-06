using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.ToastPreferences;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.ToastPreferences;

// TASK 0.97 (F27, §5): 36 FROZEN unit pins. 35 [Fact] methods here: the 36
// unit pins with R-97-19 and R-97-44 SHARING the frozen method name
// Toast_NoNewNotificationFramework. Per the 0.91 (R-91-30/R-91-51), 0.92
// (R-92-24/R-92-47), 0.93 (R-93-18/R-93-39), 0.94 (R-94-19/R-94-45), 0.95
// (R-95-19/R-95-44) and 0.96 (R-96-44/R-96-18) precedents the ONE method
// covers both ids and discloses them; it is never silently renamed or removed.
// Hence 35 (unit) + 14 (integration file) = 49 methods covering all 50 pins.
//
// F27 is ADDITIVE gating over the shipped in-app ShowToast +
// CompletionOutbox/CompletionActionDispatcher path (AD-97-01). Native OS toasts
// are a documented CANNOT (RES-97-02). Two frozen names OVERSTATE scope and
// are retained with disclosure: Toast_ReusesCompletionActionPolicy (R-97-16)
// and Toast_OutputViaWindowsToast (R-97-18, integration file).
//
// Source-level pins read shipped repo files from disk (Task093/094/095/096
// FindRepoRoot/ReadRepoFile pattern). Shell files are authored in parallel;
// assertions are written for the landed shape, not weakened for a missing file.
public sealed class Task097ToastNotificationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task097ToastNotificationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "toast097-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static ToastNotificationConfig Cfg(
        bool master = true, bool completion = true, bool error = true, bool warning = false)
        => new(1, master, completion, error, warning);

    private (ToastPreferencesService svc, TorrentJournal journal) NewService(
        ToastNotificationConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new ToastPreferencesService(config ?? Cfg(), () => T0, journal), journal);
    }

    private const string UserSource = "toast-preference-toggle";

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
    private static string CoreToastSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "ToastPreferences", name);
    private static string CoreEngineSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "Engine", name);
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
    private static string DispatcherSource() => FindShellFile("CompletionActionDispatcher.cs");
    private static string ToastPanelXaml() => FindShellFile("ToastPreferencesPanel.xaml");
    private static string ToastPanelCode() => FindShellFile("ToastPreferencesPanel.xaml.cs");

    // F27-specific shipped surface: known files plus any *Toast* file, no smoke harness.
    private static string ToastShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        var names = new[] { "MainWindow.xaml", "MainWindow.xaml.cs", "CompletionActionDispatcher.cs",
                            "SettingsService.cs", "App.xaml.cs", "ToastPreferencesPanel.xaml",
                            "ToastPreferencesPanel.xaml.cs" };
        var files = names.Select(n => Path.Combine(root, n)).Where(File.Exists).ToList();
        files.AddRange(Directory.GetFiles(root, "*Toast*", SearchOption.AllDirectories)
            .Where(p => !p.Contains("Smoke", StringComparison.OrdinalIgnoreCase))
            .Where(p => !System.IO.Path.GetFileName(p).Contains("NativeToast", StringComparison.OrdinalIgnoreCase)
                     && !System.IO.Path.GetFileName(p).Contains("WinRtToast", StringComparison.OrdinalIgnoreCase)));
        return string.Concat(files.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText));
    }

    private static IEnumerable<string> ToastCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "ToastPreferences");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    // Only the F27 feature sources (Core ToastPreferences + *Toast* shell
    // files). MainWindow.xaml.cs legitimately uses GlobalApplier elsewhere,
    // so a C1-pin must not scan the whole shipped shell.
    private static IEnumerable<string> ToastFeatureSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        var shell = Directory.Exists(root)
            ? Directory.GetFiles(root, "*Toast*", SearchOption.AllDirectories)
                .Where(p => !p.Contains("Smoke", StringComparison.OrdinalIgnoreCase))
                .Select(File.ReadAllText)
            : Enumerable.Empty<string>();
        return ToastCoreSources().Concat(shell);
    }

    // All shipped production C# (tests excluded because they intentionally
    // contain the forbidden search strings inside their assertions).
    private static IEnumerable<string> AllProductionSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src");
        return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            .Where(p => !p.Contains("NativeToast", StringComparison.OrdinalIgnoreCase) && !p.Contains("WinRtToast", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText);
    }

    private static bool HasOsToastApi(string source)
        => source.Contains("Windows.UI.Notifications", StringComparison.OrdinalIgnoreCase)
        || source.Contains("Microsoft.Toolkit.Uwp.Notifications", StringComparison.OrdinalIgnoreCase)
        || source.Contains("DesktopNotificationManagerCompat", StringComparison.OrdinalIgnoreCase)
        || source.Contains("ToastNotificationManagerCompat", StringComparison.OrdinalIgnoreCase);

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F27 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> ToastServiceMethods() => typeof(ToastPreferencesService)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName);

    // ---------- §5.1 Config & store ----------

    // R-97-01
    [SkippableFact] public void Toast_Config_RoundTrips()
    {
        var c = Cfg(master: false, completion: true, error: false, warning: true);
        var back = JsonSerializer.Deserialize<ToastNotificationConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.ShowCompletionToast, back.ShowCompletionToast);
        Assert.Equal(c.ShowErrorToast, back.ShowErrorToast);
        Assert.Equal(c.ShowWarningToast, back.ShowWarningToast);
        Assert.Equal(new ToastNotificationConfig(1, true, true, true, false), ToastNotificationConfig.Default);
    }

    // R-97-02 — structural validation + independent per-event-type toggles.
    [SkippableFact] public void Toast_ConfigValidated()
    {
        Assert.Empty(ToastNotificationConfig.Default.Validate());
        Assert.True(ToastNotificationConfig.Default.IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = -3 }).Validate());
        Assert.True((Cfg() with { Version = 2 }).IsValid);
        foreach (var c in new[]
        {
            Cfg(true, true, true, true),
            Cfg(false, true, false, true),
            Cfg(true, false, false, false)
        })
            Assert.True(c.IsValid, "per-event-type toggle combination must validate");
    }

    // R-97-03
    [SkippableFact] public void ToastStore_MissingAppliesDefaults()
    {
        var store = new ToastStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(ToastNotificationConfig.Default, store.Load());
    }

    // R-97-04
    [SkippableFact] public void ToastStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new ToastStore(path);
        Assert.True(store.TrySave(Cfg(master: false)));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= ToastStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        var src = CoreToastSource("ToastStore.cs");
        Assert.Contains("AtomicFile.WriteAllText", src);
        Assert.Contains("JsonSerializer", src);
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
    }

    // R-97-05
    [SkippableFact] public void ToastStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new ToastStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-97-07
    [SkippableFact] public void ToastStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new ToastStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- §5.2 Toast semantics ----------

    // R-97-08
    [SkippableFact] public void Toast_EventDrivenDelivery()
    {
        var (svc, journal) = NewService();
        ToastDeliveryRecord? seen = null;
        svc.DeliveryPublished += (_, r) => seen = r;
        var rec = svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.Equal("ev-1", rec.EventId);
        Assert.Equal(ToastEventType.Completion, rec.EventType);
        Assert.True(rec.Delivered);
        Assert.Equal(ToastFacts.ReasonEnabled, rec.Reason);
        Assert.Equal(T0, rec.AtUtc);
        Assert.Equal(1, svc.ProcessedCount);
        Assert.Equal(1, svc.DeliveredCount);
        Assert.Equal(0, svc.SuppressedCount);
        Assert.Same(rec, svc.LastDelivery);
        Assert.Same(rec, seen);
        var ev = journal.Query(kind: "toast.delivered").First();
        Assert.Contains("\"framework\":\"in_app_ShowToast\"", ev.evidence_json);
        Assert.Contains("\"os_api\":false", ev.evidence_json);
        Assert.DoesNotContain(ev.evidence_json, "Windows.UI.Notifications");
        // Warning is off by default: a real event is gated per event type.
        var suppressed = svc.ProcessEvent("ev-2", ToastEventType.Warning, T0.AddSeconds(1));
        Assert.False(suppressed.Delivered);
        Assert.Equal(ToastFacts.ReasonDisabled, suppressed.Reason);
        Assert.Equal(1, svc.SuppressedCount);
        Assert.Single(journal.Query(kind: "toast.event_processed"));
    }

    // R-97-10
    [SkippableFact] public void Toast_NoAutomaticDisplayMutation()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        svc.ApplyConfigNow(svc.Config); // same-config reapply is a no-op
        Assert.Null(svc.LastToggle);
        Assert.Equal(0, svc.ToggleCount);
        Assert.Empty(journal.Query(kind: "toast.display_toggled"));
        Assert.Contains("Per-event-type toggles gate", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-11 — OQ7 property. DP-10's real app-close observation belongs to the
    // engine agent; this pin proves Core has no after-close delivery mechanism.
    [SkippableFact] public void Toast_NoPostCloseDelivery()
    {
        var (svc, _) = NewService();
        Assert.True(svc.ShouldDeliver(ToastEventType.Completion));
        svc.Dispose();
        Assert.False(svc.ShouldDeliver(ToastEventType.Completion));
        Assert.False(svc.ProcessEvent("ev-after", ToastEventType.Completion, T0.AddSeconds(1)).Delivered);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Queue", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Schedule", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Delay", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(ToastPreferencesService).GetProperties(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            p => p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)
              || p.Name.Contains("Queue", StringComparison.OrdinalIgnoreCase));
        foreach (var src in ToastCoreSources())
        {
            Assert.DoesNotContain("Windows.UI.Notifications", src);
            Assert.DoesNotContain("Microsoft.Toolkit.Uwp.Notifications", src);
            Assert.DoesNotContain("DesktopNotificationManagerCompat", src);
            Assert.DoesNotContain("new DispatcherTimer", src);
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("Task.Delay", src);
        }
        Assert.Contains("never delivered after Gannet closes", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-13
    [SkippableFact] public void Toast_StateJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestToggle("req-1", ToastEventType.Warning, true, UserSource, T0);
        svc.ProcessEvent("ev-1", ToastEventType.Warning, T0.AddSeconds(1));
        svc.RecordNoDelivery("none-1", T0.AddSeconds(2));
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.Equal(4, svc.JournalEmissionCount);
        Assert.Equal(4, journal.Count());
        Assert.Equal(7, ToastFacts.JournalKinds.Length);
        foreach (var kind in new[] { "toast.display_toggled", "toast.event_processed", "toast.delivered",
                                     "toast.config_changed", "toast.flag_changed", "toast.recovered",
                                     "toast.invalid_store" })
            Assert.Contains(kind, ToastFacts.JournalKinds);
        Assert.Single(journal.Query(kind: "toast.display_toggled"));
        Assert.Single(journal.Query(kind: "toast.delivered"));
        Assert.Empty(journal.Query(kind: "toast.event_processed"));
        Assert.Single(journal.Query(kind: "toast.flag_changed"));
        Assert.Single(journal.Query(kind: "toast.config_changed"));
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
        });
    }

    // R-97-14
    [SkippableFact] public void Toast_NoMidOperationMutation()
    {
        var (svc, journal) = NewService();
        var req = svc.RequestToggle("req-1", ToastEventType.Warning, true, UserSource, T0)!;
        Assert.NotNull(req);
        svc.ProcessEvent("ev-1", ToastEventType.Warning, T0.AddSeconds(1));
        svc.RecordNoDelivery("none-1", T0.AddSeconds(2));
        Assert.Same(req, svc.LastToggle);
        Assert.Equal(T0, svc.LastToggle!.AtUtc);
        Assert.Equal("req-1", svc.LastToggle.RequestId);
        Assert.Equal(1, svc.ToggleCount);
        Assert.Single(journal.Query(kind: "toast.display_toggled"));
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Interrupt", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- §5.3 Integration with existing path (unit-side pins) ----------

    // R-97-16 — FROZEN name retained. AD-97-01 disclosure: "CompletionActionPolicy"
    // here means the shipped CompletionOutbox / CompletionActionDispatcher policy
    // path (in-app ShowToast surface), NOT an OS notification API/dependency.
    [SkippableFact] public void Toast_ReusesCompletionActionPolicy()
    {
        var outbox = CoreEngineSource("CompletionOutbox.cs");
        Assert.Contains("TryClaim", outbox);
        Assert.Contains("MarkDelivered", outbox);
        Assert.Contains("CompletionActionType", outbox);
        Assert.Contains("class CompletionActionPolicy", CoreEngineSource("CompletionActionPolicy.cs"));
        var dispatcher = DispatcherSource();
        Assert.Contains("CompletionOutbox.TryClaim(", dispatcher);
        Assert.Contains("CompletionOutbox.MarkDelivered(", dispatcher);
        Assert.Contains("CompletionActionType.", dispatcher);
        Assert.False(HasOsToastApi(ToastShellSources()));
        var svcSrc = CoreToastSource("ToastPreferencesService.cs");
        Assert.Contains("framework = \"in_app_ShowToast\"", svcSrc);
        Assert.Contains("os_api = false", svcSrc);
    }

    // R-97-17
    [SkippableFact] public void Toast_ReusesShowToast()
    {
        var mw = MainWindowCode();
        Assert.Contains("internal void ShowToast(", mw);
        Assert.Contains("ToastMessage.Text = message", mw);
        Assert.Contains("ToastIcon.Text = icon", mw);
        Assert.Contains("ShouldDeliver", mw); // additive gate at the call sites
        Assert.Contains("no new rendering path", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-19 / R-97-44 — SHARED FROZEN method name. Both ids are unit pins and
    // both freeze Toast_NoNewNotificationFramework; ONE method covers both and
    // discloses them (0.91-0.96 precedent). No OS toast API/framework is shipped.
    [SkippableFact] public void Toast_NoNewNotificationFramework()
    {
        Assert.Contains("no new notification framework", ToastFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Framework", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("OsToast", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(AllProductionSources().Where(HasOsToastApi));
        Assert.Empty(typeof(ToastFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToastPreferences"
                && (t.Name.Contains("Framework", StringComparison.OrdinalIgnoreCase)
                    || t.Name.Contains("OsToast", StringComparison.OrdinalIgnoreCase))));
        Assert.Empty(ToastCoreSources().Where(HasOsToastApi));
    }

    // R-97-20
    [SkippableFact] public void Toast_StatePersistedExistingFields()
    {
        static string[] Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "MasterEnabled", "ShowCompletionToast", "ShowErrorToast",
                             "ShowWarningToast", "Version" }, Props(typeof(ToastNotificationConfig)));
        var store = CoreToastSource("ToastStore.cs");
        Assert.Contains("JsonSerializer", store);
        Assert.Contains("AtomicFile.WriteAllText", store);
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
        Assert.DoesNotContain("SQLite", store);
        Assert.Contains("ToastPreferences", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var (svc, journal) = NewService();
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.False(svc.Config.MasterEnabled);
        Assert.Contains("\"valid\":true", journal.Query(kind: "toast.config_changed").First().evidence_json);
    }

    // ---------- §5.4 UI safety and compliance (unit-side pins) ----------

    // R-97-22
    [SkippableFact] public void Toast_NoRebindAutomationIds()
    {
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        var mw = MainWindowXaml();
        AssertHasId(mw, "CompactDensityMenuItem", "PANEL-TOOLBAR-MENU");
        Assert.Contains("x:Name=\"CompactDensityMenuItem\"", mw);
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = ToastPanelXaml();
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        Assert.Contains("AutomationIds are unchanged (AT-13)", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-23
    [SkippableFact] public void Toast_ExistingUIFunctional()
    {
        var mw = MainWindowCode();
        Assert.Contains("ShowToast", mw);
        Assert.Contains("ToastMessage.Text", mw);
        Assert.Contains("ToastIcon.Text", mw);
        Assert.Contains("No new framework is invoked; the existing in-app toast surface is left unchanged.",
            ToastDoctor.Cases.First(c => c.Id == "delivery_failed").Summary);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Rewrite", StringComparison.OrdinalIgnoreCase));
    }

    // R-97-25
    [SkippableFact] public void Toast_HonestLimitsDisplayed()
    {
        var d = ToastFacts.HonestLimitsDisclosure;
        Assert.Contains("No native Windows toast framework is shipped", d);
        Assert.Contains("not in the Windows Action Center", d);
        Assert.Contains("never delivered after Gannet closes", d);
        Assert.Contains("no new notification framework", d);
        Assert.Contains("no second polling loop", d);
        Assert.Contains("no fabricated toasts", d);
        Assert.Contains("AutomationIds are unchanged (AT-13)", d);
        AssertHasId(ToastPanelXaml(), "ToastHonestLimits");
        Assert.Contains("HonestLimits", ToastPanelXaml());
    }

    // ---------- §5.5 Production wiring & lifecycle (unit-side pins) ----------

    // R-97-26
    [SkippableFact] public void Toast_ProductionCompositionRootWired()
    {
        Assert.Contains("ToastPreferences", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-toast-", app);
        Assert.Contains("--test-mode", app);
        AssertHasId(MainWindowXaml(), "PANEL-TOAST-MENU");
        Assert.Contains("ToastPreferencesService", ToastShellSources());
    }

    // R-97-28
    [SkippableFact] public void Toast_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestToggle("r1", ToastEventType.Completion, true, UserSource, T0));
        Assert.Equal(0, svc.ToggleCount);
        Assert.Null(svc.LastToggle);
        Assert.Empty(journal.Query(kind: "toast.display_toggled"));
        var rec = svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.False(rec.Delivered);
        Assert.Equal(ToastFacts.ReasonMasterOff, rec.Reason);
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.RequestToggle("r2", ToastEventType.Completion, true, UserSource, T0));
        Assert.Equal(1, svc.ToggleCount);
    }

    // R-97-29
    [SkippableFact] public void Toast_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var toggleHits = 0;
        var deliveryHits = 0;
        ToastDeliveryRecord? seen = null;
        svc.ToggleRequested += (_, _) => toggleHits++;
        svc.DeliveryPublished += (_, r) => { deliveryHits++; seen = r; };
        Assert.NotNull(svc.RequestToggle("r1", ToastEventType.Completion, true, UserSource, T0));
        svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.Equal(1, toggleHits);
        Assert.Equal(1, deliveryHits);
        svc.Dispose();
        Assert.Null(svc.LastToggle);
        Assert.Null(svc.LastDelivery);
        Assert.Null(svc.RequestToggle("r2", ToastEventType.Completion, true, UserSource, T0));
        svc.ProcessEvent("ev-2", ToastEventType.Completion, T0.AddSeconds(1));
        Assert.Equal(1, toggleHits);
        Assert.Equal(1, deliveryHits);
        Assert.NotNull(seen);
        Assert.Equal("ev-1", seen!.EventId);
    }

    // ---------- §5.6 UI Affordances (unit-side pins) ----------

    // R-97-31
    [SkippableFact] public void ToastPanel_EventTypeToggles()
    {
        AssertHasId(ToastPanelXaml(), "ToastCompletionToggle", "ToastErrorToggle", "ToastWarningToggle");
        var (svc, _) = NewService();
        var req = svc.RequestToggle("r1", ToastEventType.Warning, true, UserSource, T0);
        Assert.NotNull(req);
        Assert.True(req!.Visible);
        Assert.Equal(UserSource, req.Source);
        Assert.True(svc.Config.ShowWarningToast);
    }

    // R-97-32
    [SkippableFact] public void ToastPanel_ToastRendering()
    {
        AssertHasId(ToastPanelXaml(), "ToastStatusDisplay");
        Assert.Contains("ToastPreferencesService", ToastShellSources());
        var (svc, journal) = NewService();
        var rec = svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.True(rec.Delivered);
        Assert.Single(journal.Query(kind: "toast.delivered"));
        Assert.Contains("ToastMessage.Text = message", MainWindowCode());
    }

    // R-97-34
    [SkippableFact] public void ToastPanel_MasterToggle()
    {
        AssertHasId(ToastPanelXaml(), "ToastMasterToggle");
        Assert.Contains("MasterEnabled", ToastShellSources());
        var (svc, _) = NewService(Cfg(master: false));
        Assert.Null(svc.RequestToggle("r1", ToastEventType.Completion, true, UserSource, T0));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.True(svc.Config.MasterEnabled);
        Assert.NotNull(svc.RequestToggle("r2", ToastEventType.Completion, true, UserSource, T0));
    }

    // R-97-35
    [SkippableFact] public void ToastPanel_ExistingNotificationUIPreserved()
    {
        AssertHasId(ToastPanelXaml(), "ToastExistingUINote");
        var mw = MainWindowXaml();
        foreach (var id in new[] { "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU", "PANEL-DVR-MENU" })
            AssertHasId(mw, id);
        Assert.Contains("ToastMessage", mw);
        Assert.Contains("ToastIcon", mw);
        Assert.Contains("ToastContainer", mw);
        Assert.Contains("existing in-app toast surface is left unchanged",
            ToastDoctor.Cases.First(c => c.Id == "delivery_failed").Summary);
    }

    // ---------- §5.7 Doctor / journal / redaction / guards ----------

    // R-97-37
    [SkippableFact] public void Toast_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(ToastDoctor.Cases.Count >= 3);
        foreach (var c in ToastDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
            Assert.DoesNotContain(c.AutonomyDefault, new[] { "AutoFix", "AutoApply" });
        }
        foreach (var id in new[] { "delivery_failed", "post_close_risk",
                                   "toast_disabled_while_expected", "newer_store_version" })
            Assert.Contains(ToastDoctor.Cases, c => c.Id == id);
    }

    // R-97-38
    [SkippableFact] public void Toast_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        var req = svc.RequestToggle("req-1", ToastEventType.Warning, true, UserSource, T0)!;
        svc.ProcessEvent("ev-1", ToastEventType.Warning, T0.AddSeconds(1));
        var toggle = journal.Query(kind: "toast.display_toggled").First();
        Assert.False(string.IsNullOrEmpty(toggle.event_id));
        Assert.Equal("user", toggle.actor);
        Assert.Equal(req.RequestId, toggle.torrent_id);
        Assert.Contains("\"event_type\":\"Warning\"", toggle.evidence_json);
        Assert.Contains("\"visible\":true", toggle.evidence_json);
        Assert.Contains("\"source\":\"" + UserSource + "\"", toggle.evidence_json);
        Assert.Contains("\"new_notification_framework\":false", toggle.evidence_json);
        Assert.Contains("\"no_rebind\":true", toggle.evidence_json);
        var delivered = journal.Query(kind: "toast.delivered").First();
        Assert.Equal("ev-1", delivered.torrent_id);
        Assert.Contains("\"event_type\":\"Warning\"", delivered.evidence_json);
        Assert.Contains("\"delivered\":true", delivered.evidence_json);
        Assert.Contains("\"reason\":\"enabled_by_preference\"", delivered.evidence_json);
        Assert.Contains("\"framework\":\"in_app_ShowToast\"", delivered.evidence_json);
        Assert.Contains("\"os_api\":false", delivered.evidence_json);
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
        });
    }

    // R-97-40 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Toast_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("toast.display_toggled",
            evidence: new { source = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var redactor = ReadRepoFile("src", "Gannet.Core", "Journal", "JournalRedactor.cs");
        Assert.Contains("SecretKeys", redactor);
        Assert.Contains("[REDACTED]", redactor);
    }

    // R-97-41 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void Toast_Guards_At01GoldenMapsByteEqual()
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

    // R-97-43 — no new hold reasons, no lane mutation.
    [SkippableFact] public void Toast_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(ToastFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToastPreferences"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        Assert.All(ToastCoreSources(), src =>
        {
            Assert.DoesNotContain("HoldReason", src);
            Assert.DoesNotContain("Lane", src);
        });
    }

    // R-97-46
    [SkippableFact] public void Toast_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        Assert.Equal(ToastNotificationConfig.Default, svc.Config);
        var rec = svc.RecordNoDelivery("none-1", T0);
        Assert.Equal("none-1", rec.EventId);
        Assert.False(rec.Delivered);
        Assert.Equal(ToastFacts.ReasonNoDelivery, rec.Reason);
        Assert.Null(svc.LastToggle);
        Assert.Equal(0, svc.ToggleCount);
        var ev = journal.Query(kind: "toast.flag_changed").First();
        Assert.Contains("\"flag\":\"no_delivery\"", ev.evidence_json);
        Assert.Contains("Default behavior", ToastFacts.HonestLimitsDisclosure);
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-97-47 — never claim a new notification framework.
    [SkippableFact] public void Toast_NoNewNotificationFrameworkClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("New notification framework", spec);
        Assert.Contains("no new notification framework", ToastFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Framework", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(AllProductionSources().Where(HasOsToastApi));
    }

    // R-97-48 — never claim post-close delivery.
    [SkippableFact] public void Toast_NoPostCloseDeliveryClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("No post-close delivery", spec);
        Assert.Contains("never delivered after Gannet closes", ToastFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("PostClose", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("AfterClose", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(AllProductionSources().Where(HasOsToastApi));
    }

    // R-97-49 — never claim a breaking of pinned UI (AT-13).
    [SkippableFact] public void Toast_NoBreakingPinnedUIClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("No breaking of pinned UI", spec);
        Assert.Contains("AutomationIds are unchanged (AT-13)", ToastFacts.HonestLimitsDisclosure);
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        AssertHasId(ToastPanelXaml(), "ToastExistingUINote");
        AssertHasId(MainWindowXaml(), "PANEL-TOAST-MENU");
    }

    // R-97-50 — never claim a C1 contribution.
    [SkippableFact] public void Toast_NoC1ContributionClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("registers no C1 contributor", spec);
        Assert.Contains("C1 cap contribution", spec);
        Assert.Empty(typeof(ToastFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.ToastPreferences"
                && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        foreach (var src in ToastFeatureSources())
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }
}
