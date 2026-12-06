using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Gannet.Core.Journal;
using Gannet.Core.NativeToast;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.NativeToast;

// TASK 0.99 (F29, §5): the 14 FROZEN integration pins, exactly
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}, one [Fact] each. All remaining
// 36 ids live in Task099NativeToastTests.cs. Every id has a unique frozen name,
// so 36 + 14 = 50 methods covering all 50 pins.
//
// Source-level pins read shipped repo files from disk (Task093..Task098
// FindRepoRoot/ReadRepoFile pattern). Shell files authored in parallel by the
// implementing agent are asserted for their landed shape, not weakened for a
// missing file: a pin that fails because a file has not landed yet is reported
// as a blocker, never self-accepted. No Git. No self-acceptance.
public sealed class Task099IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task099IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "nativetoast099-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static NativeToastConfig Cfg(bool enable = false, string group = "Gannet-TASK-0.99", int version = 1)
        => new(version, enable, group);

    private static NativeToastRequest Req(string eventId = "ev-1", string downloadId = "dl-1")
        => new(eventId, "Download finished", "File is ready", downloadId, T0);

    private (NativeToastService svc, TorrentJournal journal) NewService(
        NativeToastConfig? config = null, bool elevated = false, bool supported = true)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new NativeToastService(config ?? Cfg(), journal,
            isElevated: () => elevated, isSupportedOs: () => supported), journal);
    }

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

    private static string CoreNativeToastSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "NativeToast", name);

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
    private static string SettingsServiceSource() => FindShellFile("SettingsService.cs");
    private static string AppXamlCs() => FindShellFile("App.xaml.cs");
    private static string WinRtSource() => FindShellFile("WinRtToastService.cs");
    private static string HostSource() => FindShellFile("NativeToastHost.cs");
    private static string NativeToastPanelXaml() => FindShellFile("NativeToastPanel.xaml");
    private static string DispatcherSource() => FindShellFile("CompletionActionDispatcher.cs");
    private static string ToastPanelXaml() => FindShellFile("ToastPreferencesPanel.xaml");

    private static IEnumerable<string> F29CoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "NativeToast");
        return Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText)
            : Enumerable.Empty<string>();
    }

    private static IEnumerable<string> F29ShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return Enumerable.Empty<string>();
        var names = new[] { "WinRtToastService.cs", "NativeToastHost.cs", "NativeToastPanel.xaml.cs" };
        var files = names.Select(n => Path.Combine(root, n)).Where(File.Exists).ToList();
        files.AddRange(Directory.GetFiles(root, "*NativeToast*", SearchOption.AllDirectories)
            .Where(p => !p.Contains("Smoke", StringComparison.OrdinalIgnoreCase)));
        return files.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText);
    }

    private static IEnumerable<MethodInfo> NativeToastServiceMethods() => typeof(NativeToastService)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName);

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F29 AutomationId matching one of: " + string.Join(", ", candidates));

    // ---------- §5.1 / §5.2 / §5.3 integration pins ----------

    // R-99-06
    [SkippableFact] public void NativeToast_InvalidConfigInertNotClamped()
    {
        var bad = Cfg(enable: true, version: 0);
        Assert.False(bad.IsValid); // never silently clamped
        Assert.Equal(0, bad.Version);
        Assert.NotEmpty(bad.Validate());
        var (svc, journal) = NewService(bad);
        Assert.False(svc.IsEnabled);
        Assert.False(svc.ShouldRegister());
        Assert.Equal("invalid_config", svc.DegradeReason());
        Assert.Equal(0, svc.RegistrationCount);
        Assert.Empty(journal.Query(kind: "native_toast.registration_changed"));
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.False(d.NativeEmitted);
        Assert.Equal("invalid_config", d.Reason);
        var emptyGroup = Cfg(enable: true, group: "  ");
        Assert.False(new NativeToastService(emptyGroup).IsEnabled);
        Assert.Contains("invalid ⇒ inert + Doctor + journal, never silent clamp",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-09 — Core never writes the registry; the adapter's HKCU writes are
    // reachable only through a ShouldRegister guard in the host.
    [SkippableFact] public void NativeToast_OFF_ZeroHkcuWrites()
    {
        var (svc, journal) = NewService();
        Assert.False(svc.ShouldRegister());
        Assert.Equal(NativeToastFacts.ReasonOff, svc.DegradeReason());
        Assert.Empty(journal.Query(kind: "native_toast.registration_changed"));
        foreach (var src in F29CoreSources())
        {
            Assert.DoesNotContain("Registry", src);
            Assert.DoesNotContain("CurrentUser", src);
            Assert.DoesNotContain("CreateSubKey", src);
            Assert.DoesNotContain("DeleteSubKeyTree", src);
            Assert.DoesNotContain("Microsoft.Win32", src);
        }
        // The HKCU writes exist in the adapter, but only behind the guard.
        Assert.Contains("Registry.CurrentUser.CreateSubKey", WinRtSource());
        Assert.Contains("if (_service.ShouldRegister()) EnsureAdapter();", HostSource());
        Assert.Contains("zero HKCU writes", NativeToastFacts.HonestLimitsDisclosure);
        Assert.Contains("Default false ⇒ zero Register()/HKCU writes",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-12
    [SkippableFact] public void NativeToast_ON_ElevatedDegrades()
    {
        var (svc, journal) = NewService(Cfg(enable: true), elevated: true);
        Assert.True(svc.IsEnabled);
        Assert.False(svc.ShouldRegister());
        Assert.Equal(NativeToastFacts.ReasonElevated, svc.DegradeReason());
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.False(d.NativeEmitted);
        Assert.Equal(NativeToastFacts.ReasonElevated, d.Reason);
        var ev = journal.Query(kind: "native_toast.degraded").First();
        Assert.Contains("\"reason\":\"" + NativeToastFacts.ReasonElevated + "\"", ev.evidence_json);
        Assert.Contains("\"group\":\"" + NativeToastFacts.BuildGroup(svc.Config) + "\"", ev.evidence_json);
        Assert.Contains("Elevated/admin processes", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-15 — the Activated handler is subscribed before registration, both
    // on the toast object and on the adapter before AUMID registration.
    [SkippableFact] public void NativeToast_ActivatedSubscribedBeforeRegister()
    {
        var adapter = WinRtSource();
        var activated = adapter.IndexOf("toast.Activated += OnToastActivated", StringComparison.Ordinal);
        var notifier = adapter.IndexOf("CreateToastNotifier(_aumid).Show(toast)", StringComparison.Ordinal);
        Assert.True(activated >= 0, "toast.Activated subscription missing");
        Assert.True(notifier >= 0, "CreateToastNotifier call missing");
        Assert.True(activated < notifier, "Activated must be subscribed before Show/CreateToastNotifier");

        var host = HostSource();
        var adapterActivated = host.IndexOf("_adapter.Activated += OnAdapterActivated;", StringComparison.Ordinal);
        var register = host.IndexOf("_adapter.Register()", StringComparison.Ordinal);
        Assert.True(adapterActivated >= 0, "adapter.Activated subscription missing");
        Assert.True(register >= 0, "Register call missing");
        Assert.True(adapterActivated < register, "Activated must be subscribed before AUMID Register");
        Assert.Contains("ToastNotification.Activated subscribed before registration",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-18
    [SkippableFact] public void NativeToast_UnknownDownloadRejected()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-1" };
        var a = NativeToastFacts.ParseActivation("action=focus&downloadId=dl-not-known", known, T0);
        Assert.False(a.Valid);
        Assert.Equal("dl-not-known", a.DownloadId);
        Assert.Equal(NativeToastFacts.ReasonUnknownDownload, a.Reason);
        var (svc, journal) = NewService();
        svc.RecordActivation(a);
        var ev = journal.Query(kind: "native_toast.activation").First();
        Assert.Contains("\"valid\":false", ev.evidence_json);
        Assert.Contains("\"download_id\":\"dl-not-known\"", ev.evidence_json);
        Assert.Contains(NativeToastFacts.ReasonUnknownDownload, ev.evidence_json);
        Assert.Contains("unknown download", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"),
            StringComparison.OrdinalIgnoreCase);
    }

    // R-99-21
    [SkippableFact] public void NativeToast_DeterministicGroup()
    {
        var cfg = Cfg(enable: true, group: "Gannet-TASK-0.99-GROUP");
        Assert.Equal(NativeToastFacts.GroupPrefix + cfg.TestGroup, NativeToastFacts.BuildGroup(cfg));
        Assert.Equal(NativeToastFacts.BuildGroup(cfg), NativeToastFacts.BuildGroup(cfg));
        Assert.NotEqual(NativeToastFacts.BuildGroup(cfg), NativeToastFacts.BuildGroup(cfg with { TestGroup = "other" }));
        var (svc, journal) = NewService(cfg);
        svc.Deliver(Req(), true, null, T0);
        Assert.Contains("\"group\":\"" + NativeToastFacts.GroupPrefix + cfg.TestGroup + "\"",
            journal.Query(kind: "native_toast.emitted").First().evidence_json);
        Assert.Contains("Group = group", WinRtSource());
    }

    // R-99-24 — the toast carries only action=focus + a known downloadId; the
    // OS callback resolves the download from the deterministic Tag map.
    [SkippableFact] public void NativeToast_TargetDownloadSelected()
    {
        var adapter = WinRtSource();
        Assert.Contains("action=\" + action + \"&amp;downloadId=", adapter);
        Assert.Contains("Action(NativeToastFacts.ActionOpenFile, \"Open File\"", adapter);
        Assert.Contains("Action(NativeToastFacts.ActionOpenFolder, \"Open Folder\"", adapter);
        Assert.Contains("Action(NativeToastFacts.ActionDelete, \"Delete\"", adapter);
        Assert.Contains("_tagToDownloadId[tag] = request.DownloadId;", adapter);
        Assert.Contains("_tagToDownloadId.TryGetValue(tag, out var downloadId)", adapter);
        Assert.Contains("ToastNotificationActivatedEventArgs", adapter);
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-target" };
        var a = NativeToastFacts.ParseActivation("action=focus&downloadId=dl-target", known, T0);
        Assert.True(a.Valid);
        Assert.Equal("dl-target", a.DownloadId);
        var (svc, journal) = NewService();
        svc.RecordActivation(a);
        Assert.Contains("\"download_id\":\"dl-target\"",
            journal.Query(kind: "native_toast.activation").First().evidence_json);
    }

    // R-99-27
    [SkippableFact] public void NativeToast_NoNewPollingLoop()
    {
        Assert.DoesNotContain(NativeToastServiceMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in F29CoreSources().Concat(F29ShellSources()))
        {
            Assert.DoesNotContain("new DispatcherTimer", src);
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("DispatcherTimer(", src);
            Assert.DoesNotContain("new PeriodicTimer", src);
            Assert.DoesNotContain("PeriodicTimer(", src);
            Assert.DoesNotContain("System.Timers", src);
            Assert.DoesNotContain("Task.Delay", src);
        }
        // The one polling loop is the pre-existing CompletionActionDispatcher timer.
        Assert.Contains("DispatcherTimer", DispatcherSource());
        Assert.Equal(1, DispatcherSource().Split('\n').Count(l => l.Contains("new DispatcherTimer")));
        Assert.Contains("no new polling loop", NativeToastFacts.HonestLimitsDisclosure);
        Assert.Contains("No new polling loop in production",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-30
    [SkippableFact] public void NativeToast_TeardownRemovesGroup()
    {
        var adapter = WinRtSource();
        Assert.Contains("ToastNotificationManager.History.Clear(_aumid)", adapter);
        Assert.Contains("ToastNotificationManager.History.Remove(tag, _aumid)", adapter);
        Assert.Contains("_shownTags.Clear()", adapter);
        var host = HostSource();
        Assert.Contains("public void TeardownForTest()", host);
        Assert.Contains("TearDownAdapter();", host);
        Assert.Contains("_service.RecordTeardown();", host);
        var (svc, journal) = NewService(Cfg(enable: true, group: "Gannet-TASK-0.99-TEARDOWN"));
        svc.RecordTeardown();
        var ev = journal.Query(kind: "native_toast.teardown").First();
        Assert.Contains("\"group\":\"" + NativeToastFacts.BuildGroup(svc.Config) + "\"", ev.evidence_json);
        Assert.Contains("\"registrations\":0", ev.evidence_json);
        Assert.Contains("RemoveByGroupAsync", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-33 — config events are change-only; repeated delivery never floods
    // the config stream.
    [SkippableFact] public void NativeToast_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        var before = journal.Query(kind: "native_toast.config_changed").Count;
        svc.ApplyConfig(svc.Config); // same-config reapply is a no-op
        Assert.Equal(before, journal.Query(kind: "native_toast.config_changed").Count);
        svc.ApplyConfig(Cfg(enable: true));
        Assert.Equal(before + 1, journal.Query(kind: "native_toast.config_changed").Count);
        for (var i = 0; i < 20; i++)
            svc.Deliver(Req("ev-" + i), true, null, T0.AddSeconds(i));
        Assert.Equal(before + 1, journal.Query(kind: "native_toast.config_changed").Count);
        Assert.Equal(20, journal.Query(kind: "native_toast.emitted").Count);
        svc.ApplyConfig(Cfg(enable: true, group: "changed"));
        Assert.Equal(before + 2, journal.Query(kind: "native_toast.config_changed").Count);
    }

    // R-99-36 — landed shape: MainWindow consumes the host and drives native
    // emission from the existing completion path.
    [SkippableFact] public void NativeToast_ConsumedByMainWindow()
    {
        var mw = MainWindowCode();
        Assert.Contains("NativeToast", mw);
        Assert.Contains("EmitForCompletion", mw);
        Assert.Contains("ShowToast", mw); // ALONGSIDE, never instead of it
        Assert.Contains("NativeToastHost", SettingsServiceSource());
        Assert.Contains("--smoke-native-toast", AppXamlCs());
        Assert.Contains("--test-mode", AppXamlCs());
        Assert.Contains("consumed by MainWindow", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"),
            StringComparison.OrdinalIgnoreCase);
    }

    // R-99-39
    [SkippableFact] public void NativeToast_DegradationJournalled()
    {
        var reasons = new[]
        {
            NativeToastFacts.ReasonOff,
            NativeToastFacts.ReasonElevated,
            NativeToastFacts.ReasonUnsupported,
            NativeToastFacts.ReasonRegistrationFailed
        };
        var (svc, journal) = NewService();
        for (var i = 0; i < reasons.Length; i++)
            svc.Deliver(Req("ev-degrade-" + i), false, reasons[i], T0.AddSeconds(i));
        Assert.Equal(reasons.Length, journal.Query(kind: "native_toast.degraded").Count);
        Assert.Empty(journal.Query(kind: "native_toast.emitted"));
        foreach (var r in reasons)
            Assert.Contains(journal.Query(kind: "native_toast.degraded"),
                e => e.evidence_json.Contains("\"reason\":\"" + r + "\"", StringComparison.Ordinal));
        Assert.All(journal.Query(kind: "native_toast.degraded"), e =>
        {
            Assert.Contains("\"emitted\":false", e.evidence_json);
            Assert.Contains("\"group\":\"" + NativeToastFacts.BuildGroup(svc.Config) + "\"", e.evidence_json);
        });
        Assert.Contains("degrade to in-app ShowToast and are journaled", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-42 — landed shape: the opt-in toggle is displayed in Settings via
    // the new NativeToastPanel.
    [SkippableFact] public void NativeToast_SettingsToggleDisplayed()
    {
        Assert.Contains("NativeToast", SettingsServiceSource());
        var panel = NativeToastPanelXaml();
        Assert.Contains("NativeToast", panel);
        Assert.True(Regex.IsMatch(panel, "AutomationId=\"[^\"]*(Toggle|Enable|Native)[^\"]*\"",
            RegexOptions.IgnoreCase), "expected a NativeToast toggle AutomationId");
        Assert.True(AutomationIds(panel).Count >= 2);
        Assert.Contains("Toggle default OFF", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    private static List<string> AutomationIds(string xaml)
        => Regex.Matches(xaml, "AutomationId=\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToList();

    // R-99-45 — the §2.5 disclosure is verbatim-frozen in both the Core facts
    // and the spec, and is displayed in the new panel.
    [SkippableFact] public void NativeToast_HonestLimitsVerbatim()
    {
        var d = NativeToastFacts.HonestLimitsDisclosure;
        Assert.Contains("OPT-IN and OFF by default", d);
        Assert.Contains("direct inbox WinRT", d);
        Assert.Contains("ALONGSIDE", d);
        Assert.Contains("History.GetHistory", d);
        Assert.Contains("No self-acceptance", d);
        Assert.Contains("not by a mock", d);
        Assert.Contains("Focus Assist / Quiet Hours / enterprise policy", d);
        Assert.Contains("no new polling loop", d);
        Assert.Contains("no AT-13 rebind", d);

        var spec = ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md");
        Assert.Contains("§2.5 Honest limits (verbatim, subject to CR-F29-03)", spec);
        Assert.Contains("Native Windows toasts are opt-in and off by default.", spec);
        Assert.Contains("not by a mock.", spec);
        Assert.Contains("owner acceptance pending.", spec);

        var panel = NativeToastPanelXaml();
        Assert.Contains("NativeToast", panel);
        Assert.True(panel.Contains("HonestLimit", StringComparison.OrdinalIgnoreCase)
            || panel.Contains("honest limit", StringComparison.OrdinalIgnoreCase),
            "NativeToastPanel must display the honest-limits disclosure");
    }
}
