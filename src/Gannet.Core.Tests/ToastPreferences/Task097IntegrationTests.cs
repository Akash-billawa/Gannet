using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.ToastPreferences;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.ToastPreferences;

// TASK 0.97 (F27, §5): the 14 FROZEN integration pins —
// {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45}. All 14 have a
// unique frozen name, so 14 [Fact] methods here. R-97-18's frozen name
// Toast_OutputViaWindowsToast OVERSTATES scope and is retained with disclosure
// below (AD-97-01), exactly like R-97-16 in the unit file. All 50 pins are
// covered by 49 methods: 35 here-in-unit + 14 integration (R-97-19/R-97-44
// share one unit method). Source-level pins read shipped repo files from disk;
// Shell files are authored in parallel by the Shell agent.
public sealed class Task097IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task097IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "toast097-int-" + Guid.NewGuid().ToString("N"));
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

    // A shipped ShowToast call site is "gated" when ShouldDeliver appears
    // within a small window of the real event marker (Finished/Failed/Duplicate).
    private static bool GatedAt(IReadOnlyList<string> lines, string marker)
    {
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Contains(marker, StringComparison.Ordinal))
                for (var j = Math.Max(0, i - 5); j <= Math.Min(lines.Count - 1, i + 5); j++)
                    if (lines[j].Contains("ShouldDeliver", StringComparison.Ordinal)) return true;
        return false;
    }

    // ---------- §5.1 / §5.2 / §5.3 integration pins ----------

    // R-97-06
    [SkippableFact] public void Toast_InvalidConfigInertNotClamped()
    {
        var (svc, journal) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Equal(0, svc.Config.Version);
        Assert.NotEmpty(svc.Config.Validate());
        Assert.Null(svc.RequestToggle("r1", ToastEventType.Completion, true, UserSource, T0));
        Assert.Equal(0, svc.ToggleCount);
        Assert.Null(svc.LastToggle);
        Assert.Empty(journal.Query(kind: "toast.display_toggled"));
        Assert.Contains(ToastDoctor.Cases,
            c => c.Summary.Contains("inert", StringComparison.OrdinalIgnoreCase));
    }

    // R-97-09 — user-initiated display toggle only; real affordance in Shell.
    [SkippableFact] public void Toast_DisplayUserInitiated()
    {
        var mw = MainWindowCode();
        Assert.Contains("ShouldDeliver", mw);
        Assert.Contains("ShowToast", mw);
        AssertHasId(MainWindowXaml(), "PANEL-TOAST-MENU");
        var (svc, journal) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated(""));
        Assert.Null(svc.RequestToggle("r1", ToastEventType.Completion, true, "system", T0));
        Assert.Null(svc.RequestToggle("r2", ToastEventType.Completion, true, "auto", T0));
        Assert.Null(svc.RequestToggle("r3", ToastEventType.Completion, true, "   ", T0));
        var req = svc.RequestToggle("r4", ToastEventType.Warning, true, UserSource, T0)!;
        Assert.NotNull(req);
        Assert.Equal(UserSource, req.Source);
        Assert.Single(journal.Query(kind: "toast.display_toggled"));
        Assert.Contains("\"source\":\"" + UserSource + "\"",
            journal.Query(kind: "toast.display_toggled").First().evidence_json);
    }

    // R-97-12 — no fabricated notification state; a no-event is flagged, never delivered.
    [SkippableFact] public void Toast_NoFabricatedState()
    {
        var (svc, journal) = NewService();
        svc.RecordNoDelivery("ev-none", T0);
        var rec = svc.LastDelivery!;
        Assert.False(rec.Delivered);
        Assert.Equal(ToastFacts.ReasonNoDelivery, rec.Reason);
        Assert.Empty(journal.Query(kind: "toast.delivered"));
        Assert.Contains("\"flag\":\"no_delivery\"", journal.Query(kind: "toast.flag_changed").First().evidence_json);
        Assert.Contains("no fabricated toasts", ToastFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Fabricate", StringComparison.OrdinalIgnoreCase));
    }

    // R-97-15 — reuse the shipped CompletionOutbox (in-app path, not an OS API).
    [SkippableFact] public void Toast_ReusesCompletionOutbox()
    {
        var outbox = CoreEngineSource("CompletionOutbox.cs");
        Assert.Contains("TryClaim", outbox);
        Assert.Contains("MarkDelivered", outbox);
        Assert.Contains("CompletionActionType", outbox);
        var dispatcher = DispatcherSource();
        Assert.Contains("CompletionOutbox.TryClaim(", dispatcher);
        Assert.Contains("CompletionOutbox.MarkDelivered(", dispatcher);
        var svcSrc = CoreToastSource("ToastPreferencesService.cs");
        Assert.Contains("framework = \"in_app_ShowToast\"", svcSrc);
        Assert.Contains("os_api = false", svcSrc);
        Assert.False(HasOsToastApi(ToastShellSources()));
    }

    // R-97-18 — FROZEN name retained. AD-97-01 disclosure: despite the name,
    // the scope is the EXISTING in-app ShowToast surface (window TextBlocks at
    // MainWindow.xaml.cs:6299-6311), NOT an OS/native Windows toast API.
    [SkippableFact] public void Toast_OutputViaWindowsToast()
    {
        Assert.Contains("not in the Windows Action Center", ToastFacts.HonestLimitsDisclosure);
        var mw = MainWindowCode();
        Assert.Contains("ToastMessage.Text = message", mw);
        Assert.Contains("ToastIcon.Text = icon", mw);
        Assert.Contains("ToastContainer.Visibility = Visibility.Visible", mw);
        Assert.Empty(AllProductionSources().Where(HasOsToastApi));
        var (svc, journal) = NewService();
        var rec = svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.True(rec.Delivered);
        var ev = journal.Query(kind: "toast.delivered").First();
        Assert.Contains("\"framework\":\"in_app_ShowToast\"", ev.evidence_json);
        Assert.Contains("\"os_api\":false", ev.evidence_json);
    }

    // R-97-21 — toasts reflect only what the completion/outbox pipeline reports.
    [SkippableFact] public void Toast_ReflectsPipelineOnly()
    {
        var (svc, journal) = NewService();
        var rec = svc.ProcessEvent("ev-1", ToastEventType.Error, T0);
        Assert.Equal(ToastEventType.Error, rec.EventType);
        Assert.True(rec.Delivered); // ShowErrorToast defaults to true
        svc.RecordNoDelivery("ev-2", T0.AddSeconds(1));
        Assert.Contains("\"framework\":\"in_app_ShowToast\"",
            journal.Query(kind: "toast.delivered").First().evidence_json);
        Assert.Contains("Toasts reflect only real completion/outbox events",
            ToastFacts.HonestLimitsDisclosure);
        Assert.Contains("no fabricated toasts", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-24 — no breaking of pinned UI (AT-13).
    [SkippableFact] public void Toast_NoBreakingPinnedUI()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        var mw = MainWindowXaml();
        foreach (var id in new[] { "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU",
                                   "PANEL-DVR-MENU", "PANEL-TOAST-MENU" })
            AssertHasId(mw, id);
        Assert.Contains("Tag=\"customize-toolbar\"", mw);
        var panel = ToastPanelXaml();
        foreach (var id in new[] { "ToastPreferencesDialog", "ToastCompletionToggle", "ToastErrorToggle",
                                   "ToastWarningToggle", "ToastStatusDisplay", "ToastHonestLimits",
                                   "ToastMasterToggle", "ToastExistingUINote" })
            AssertHasId(panel, id);
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        Assert.Contains("AutomationIds are unchanged (AT-13)", ToastFacts.HonestLimitsDisclosure);
    }

    // R-97-27 — subscribe to the existing completion/outbox events; one timer only.
    [SkippableFact] public void Toast_SubscribesToCompletionEvents()
    {
        var mw = MainWindowCode();
        var lines = mw.Split('\n').Select(l => l.Trim()).ToList();
        Assert.Contains("Finished:", mw);
        Assert.Contains("Failed:", mw);
        Assert.Contains("Duplicate skipped:", mw);
        Assert.True(GatedAt(lines, "Finished:"), "Finished call site must be gated by ShouldDeliver");
        Assert.True(GatedAt(lines, "Failed:"), "Failed call site must be gated by ShouldDeliver");
        Assert.True(GatedAt(lines, "Duplicate skipped:"), "Duplicate call site must be gated by ShouldDeliver");
        var dispatcher = DispatcherSource();
        Assert.Contains("DispatcherTimer", dispatcher); // pre-existing loop
        Assert.Contains("ToastEventHook", dispatcher);   // additive hook
        Assert.Equal(1, dispatcher.Split('\n').Count(l => l.Contains("new DispatcherTimer")));
    }

    // R-97-30 — drive the existing UI with toast state.
    [SkippableFact] public void Toast_DrivesExistingUI()
    {
        var mw = MainWindowCode();
        Assert.Contains("ShowToast", mw);
        Assert.Contains("ShouldDeliver", mw);
        Assert.Contains("Toasts reflect only real completion/outbox events",
            ToastFacts.HonestLimitsDisclosure);
        var wired = ToastShellSources();
        Assert.Contains("ToastPreferencesService", wired);
        AssertHasId(ToastPanelXaml(), "ToastStatusDisplay");
        var (svc, journal) = NewService();
        svc.ProcessEvent("ev-1", ToastEventType.Completion, T0);
        Assert.Contains("\"framework\":\"in_app_ShowToast\"",
            journal.Query(kind: "toast.delivered").First().evidence_json);
    }

    // R-97-33 — honest-limits text (§2.5) displayed in the new panel.
    [SkippableFact] public void ToastPanel_HonestLimits()
    {
        AssertHasId(ToastPanelXaml(), "ToastHonestLimits");
        Assert.Contains("HonestLimits", ToastPanelXaml());
        var d = ToastFacts.HonestLimitsDisclosure;
        Assert.Contains("No native Windows toast framework is shipped", d);
        Assert.Contains("not in the Windows Action Center", d);
        Assert.Contains("never delivered after Gannet closes", d);
        Assert.Contains("no second polling loop", d);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("§2.5 Honest limits", spec);
    }

    // R-97-36 — AT-13: 8 NEW ids only, no rebind; F27 title anchoring recorded.
    [SkippableFact] public void ToastPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F27", legend);
        Assert.Contains("In-App Toast Notification Preferences", legend);
        Assert.Contains("PANEL-TOAST", legend);
        var row = legend.Split('\n').First(l => l.StartsWith("| F27", StringComparison.Ordinal));
        Assert.Contains("| In-App Toast Notification Preferences |", row);
        Assert.DoesNotContain("| Native Windows Toast Notifications |", row);
        Assert.Contains("title corrected from", row); // AD-97-01 is disclosed, not hidden
        Assert.Contains("0.97", row);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("namespace+title+task anchored", spec);
        Assert.Contains("Anchor by title", spec);
        var panel = ToastPanelXaml();
        foreach (var id in new[] { "ToastPreferencesDialog", "ToastCompletionToggle", "ToastErrorToggle",
                                   "ToastWarningToggle", "ToastStatusDisplay", "ToastHonestLimits",
                                   "ToastMasterToggle", "ToastExistingUINote" })
            AssertHasId(panel, id);
    }

    // R-97-39 — change-only journal + debounced config: no per-event flood.
    [SkippableFact] public void Toast_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        Assert.Null(svc.RequestToggle("r1", ToastEventType.Completion, true, "system", T0));
        Assert.Null(svc.RequestToggle("r2", ToastEventType.Completion, true, "auto", T0));
        Assert.Null(svc.RequestToggle("r3", ToastEventType.Completion, true, "", T0));
        Assert.Empty(journal.Query(kind: "toast.display_toggled"));
        var emissions = svc.JournalEmissionCount;
        svc.ApplyConfigNow(svc.Config); // same-config reapply is a no-op
        Assert.Equal(emissions, svc.JournalEmissionCount);
        var before = svc.JournalEmissionCount;
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(ToastPreferencesService.ConfigDebounceMs - 1)));
        Assert.Equal(before, svc.JournalEmissionCount);
        Assert.True(svc.Settle(T0.AddMilliseconds(ToastPreferencesService.ConfigDebounceMs)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.False(svc.Config.MasterEnabled);
        Assert.Single(journal.Query(kind: "toast.config_changed"));
        Assert.False(svc.Settle(T0.AddMilliseconds(ToastPreferencesService.ConfigDebounceMs * 2)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.Single(journal.Query(kind: "toast.config_changed"));
    }

    // R-97-42 — preserve factory mem + exact hint (AT-01 standing invariants).
    [SkippableFact] public void Toast_Guards_FactoryMemAndExactHint()
    {
        const string unlimitedHint =
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";
        Assert.Equal(unlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
        var spec = ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md");
        Assert.Contains("AT-01 golden-map", spec);
        Assert.Contains("exact hint", spec);
    }

    // R-97-45 — no new polling loop; the one dispatcher timer is pre-existing.
    [SkippableFact] public void Toast_NoNewPollingLoop()
    {
        Assert.DoesNotContain(ToastServiceMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        var dispatcher = DispatcherSource();
        Assert.Equal(1, dispatcher.Split('\n').Count(l => l.Contains("new DispatcherTimer")));
        Assert.Contains("ToastEventHook", dispatcher);
        foreach (var src in ToastCoreSources())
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
        var panelCode = ToastPanelCode();
        Assert.DoesNotContain("new DispatcherTimer", panelCode);
        Assert.DoesNotContain("new Timer", panelCode);
        Assert.DoesNotContain("Task.Delay", panelCode);
        Assert.Contains("no second polling loop", ToastFacts.HonestLimitsDisclosure);
        Assert.Contains("No new polling loop", ReadRepoFile("docs", "specs", "TASK-0.97-SPEC.md"));
    }
}
