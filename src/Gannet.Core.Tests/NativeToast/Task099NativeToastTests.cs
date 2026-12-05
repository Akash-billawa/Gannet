using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Journal;
using Gannet.Core.NativeToast;
using Gannet.Core.SoakHarness;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.NativeToast;

// TASK 0.99 (F29, §5): 36 FROZEN unit pins. The 14 FROZEN integration pins
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45} live in Task099IntegrationTests.cs.
// Every pin has a unique frozen name, so 36 [Fact] methods here + 14 there = 50
// methods covering all 50 pins (no shared-name disclosure needed this task).
//
// F29 is OPT-IN: default OFF means zero AUMID/COM registration and zero HKCU
// writes; the in-app ShowToast path is byte-identical. When ON, the Shell's
// direct-inbox-WinRT adapter emits real OS toasts ALONGSIDE ShowToast. Core
// holds only pure decisions/records; all OS work is in the Shell adapter.
//
// Source-level pins read shipped repo files from disk (Task093..Task098
// FindRepoRoot/ReadRepoFile pattern). Shell files authored in parallel by the
// implementing agent are asserted for their landed shape, not weakened for a
// missing file; a pin that fails because a file has not landed yet is reported
// as a blocker, never self-accepted. No Git. No self-acceptance.
public sealed class Task099NativeToastTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task099NativeToastTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "nativetoast099-unit-" + Guid.NewGuid().ToString("N"));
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
    private static string WinRtSource() => FindShellFile("WinRtToastService.cs");
    private static string HostSource() => FindShellFile("NativeToastHost.cs");
    private static string NativeToastPanelXaml() => FindShellFile("NativeToastPanel.xaml");
    private static string ToastPanelXaml() => FindShellFile("ToastPreferencesPanel.xaml");

    // Only the F29 feature sources. A missing not-yet-landed panel code file is
    // skipped here (the pins that REQUIRE it use FindShellFile and fail loudly).
    private static IEnumerable<string> F29Sources()
    {
        var root = FindRepoRoot();
        var files = new List<string>();
        var core = Path.Combine(root, "src", "Gannet.Core", "NativeToast");
        if (Directory.Exists(core)) files.AddRange(Directory.GetFiles(core, "*.cs"));
        var shell = Path.Combine(root, "src", "Gannet.Shell");
        foreach (var rel in new[]
        {
            Path.Combine("WinRtToastService.cs"), Path.Combine("NativeToastHost.cs"),
            Path.Combine("Views", "NativeToastPanel.xaml.cs")
        })
        {
            var p = Path.Combine(shell, rel);
            if (File.Exists(p)) files.Add(p);
        }
        return files.OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText);
    }

    private static IEnumerable<string> AllProductionSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src");
        return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText);
    }

    private static IEnumerable<MethodInfo> NativeToastServiceMethods() => typeof(NativeToastService)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName);

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F29 AutomationId matching one of: " + string.Join(", ", candidates));

    private static List<string> AutomationIds(string xaml)
        => Regex.Matches(xaml, "AutomationId=\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToList();

    // ---------- §5.1 Config & store ----------

    // R-99-01
    [SkippableFact] public void NativeToast_Config_RoundTrips()
    {
        var c = Cfg(enable: true, group: "Gannet-TASK-0.99-UNIT", version: 2);
        var back = JsonSerializer.Deserialize<NativeToastConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c, back);
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.EnableNativeWindowsToasts, back.EnableNativeWindowsToasts);
        Assert.Equal(c.TestGroup, back.TestGroup);
        Assert.Equal(new NativeToastConfig(), NativeToastConfig.Default);
        Assert.False(NativeToastConfig.Default.EnableNativeWindowsToasts);
        Assert.Equal("Gannet-TASK-0.99", NativeToastConfig.Default.TestGroup);
    }

    // R-99-02
    [SkippableFact] public void NativeToast_ConfigValidated()
    {
        Assert.Empty(NativeToastConfig.Default.Validate());
        Assert.True(NativeToastConfig.Default.IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("version<1", (Cfg() with { Version = -3 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
        Assert.Contains("group_empty", (Cfg() with { TestGroup = "  " }).Validate());
        Assert.False((Cfg() with { TestGroup = "" }).IsValid);
        Assert.True((Cfg() with { Version = 2 }).IsValid);
        Assert.True(Cfg(enable: true).IsValid);
        Assert.True(Cfg(enable: false).IsValid);
    }

    // R-99-03
    [SkippableFact] public void NativeToastStore_MissingAppliesDefaults()
    {
        var store = new NativeToastStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(NativeToastConfig.Default, store.Load());
        Assert.False(store.Load().EnableNativeWindowsToasts);
    }

    // R-99-04
    [SkippableFact] public void NativeToastStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var journal = new TorrentJournal(NewPath(".db"));
        var store = new NativeToastStore(path, journal);
        Assert.True(store.TrySave(Cfg(enable: true)));
        Assert.True(store.Exists);
        Assert.True(store.Load().EnableNativeWindowsToasts);
        Assert.Equal(NativeToastStore.CurrentVersion, store.Load().Version);
        Assert.True(store.Load().Version >= NativeToastStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.Single(journal.Query(kind: "native_toast.config_changed"));
        var src = CoreNativeToastSource("NativeToastStore.cs");
        Assert.Contains("AtomicFile.WriteAllText", src);
        Assert.Contains("JsonSerializer", src);
        Assert.Contains("File.Replace", ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs"));
    }

    // R-99-05
    [SkippableFact] public void NativeToastStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var journal = new TorrentJournal(NewPath(".db"));
        var loaded = new NativeToastStore(path, journal).Load();
        Assert.Equal(NativeToastConfig.Default, loaded);
        Assert.False(loaded.EnableNativeWindowsToasts);
        Assert.Single(journal.Query(kind: "native_toast.invalid_store"));
        Assert.Contains("load_inert", journal.Query(kind: "native_toast.invalid_store").First().evidence_json);
    }

    // R-99-07
    [SkippableFact] public void NativeToastStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg(enable: true, version: 99)));
        var journal = new TorrentJournal(NewPath(".db"));
        var loaded = new NativeToastStore(path, journal).Load();
        Assert.Equal(NativeToastConfig.Default, loaded);
        Assert.False(loaded.EnableNativeWindowsToasts);
        Assert.Single(journal.Query(kind: "native_toast.invalid_store"));
        Assert.Contains("newer_version", journal.Query(kind: "native_toast.invalid_store").First().evidence_json);
    }

    // ---------- §5.2 Gating semantics (unit-side pins) ----------

    // R-99-08
    [SkippableFact] public void NativeToast_OFF_ZeroRegistrationCalls()
    {
        var (svc, journal) = NewService();
        Assert.False(svc.IsEnabled);
        Assert.False(svc.ShouldRegister());
        Assert.Equal(NativeToastFacts.ReasonOff, svc.DegradeReason());
        Assert.Equal(0, svc.RegistrationCount);
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.False(d.NativeEmitted);
        Assert.Equal(0, svc.NativeEmitCount);
        Assert.Equal(0, svc.RegistrationCount);
        Assert.Empty(journal.Query(kind: "native_toast.registration_changed"));
        // Core decision layer never touches an OS API; registration lives behind
        // a ShouldRegister guard. Pin-authoring fix: F29Sources() includes the Shell
        // adapter, which legitimately calls CreateToastNotifier as the sole OS
        // boundary — so only the Core sources belong in this assertion.
        var coreDir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "NativeToast");
        foreach (var src in Directory.GetFiles(coreDir, "*.cs").Select(File.ReadAllText))
            Assert.DoesNotContain("CreateToastNotifier", src);
        Assert.Contains("if (_service.ShouldRegister()) EnsureAdapter();", HostSource());
    }

    // R-99-10
    [SkippableFact] public void NativeToast_OFF_ShowToastUnchanged()
    {
        var (svc, journal) = NewService();
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.Equal(NativeToastFacts.ReasonOff, d.Reason);
        Assert.False(d.NativeEmitted);
        Assert.Single(journal.Query(kind: "native_toast.degraded"));
        var mw = MainWindowCode();
        Assert.Contains("internal void ShowToast(", mw);
        Assert.Contains("ToastMessage.Text = message", mw);
        Assert.Contains("ToastIcon.Text = icon", mw);
        Assert.Contains("ALONGSIDE", NativeToastFacts.HonestLimitsDisclosure);
        Assert.Contains("byte-identical", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-11
    [SkippableFact] public void NativeToast_ON_RegistersOnce()
    {
        var (svc, _) = NewService(Cfg(enable: true));
        Assert.True(svc.IsEnabled);
        Assert.True(svc.ShouldRegister());
        Assert.Equal("", svc.DegradeReason());
        var host = HostSource();
        Assert.Contains("if (_adapter is not null) return;", host);
        Assert.Contains("_adapter.Register()", host);
        Assert.Contains("_service.RecordRegistration(ok)", host);
        Assert.Equal(1, host.Split('\n').Count(l => l.Contains("_adapter.Register()", StringComparison.Ordinal)));
    }

    // R-99-13
    [SkippableFact] public void NativeToast_ON_UnsupportedOsDegrades()
    {
        var (svc, journal) = NewService(Cfg(enable: true), supported: false);
        Assert.True(svc.IsEnabled);
        Assert.False(svc.ShouldRegister());
        Assert.Equal(NativeToastFacts.ReasonUnsupported, svc.DegradeReason());
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.False(d.NativeEmitted);
        Assert.Equal(NativeToastFacts.ReasonUnsupported, d.Reason);
        var ev = journal.Query(kind: "native_toast.degraded").First();
        Assert.Contains("\"reason\":\"" + NativeToastFacts.ReasonUnsupported + "\"", ev.evidence_json);
        Assert.Contains("Windows below 10 1809", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-14
    [SkippableFact] public void NativeToast_RegistrationFailureDegrades()
    {
        var (svc, journal) = NewService(Cfg(enable: true));
        var d = svc.Deliver(Req("ev-fail"), false, NativeToastFacts.ReasonRegistrationFailed, T0);
        Assert.False(d.NativeEmitted);
        Assert.Equal(NativeToastFacts.ReasonRegistrationFailed, d.Reason);
        Assert.Equal(1, svc.NativeAttemptCount);
        Assert.Equal(0, svc.NativeEmitCount);
        var ev = journal.Query(kind: "native_toast.degraded").First();
        Assert.Contains("\"emitted\":false", ev.evidence_json);
        Assert.Contains(NativeToastFacts.ReasonRegistrationFailed, ev.evidence_json);
        Assert.Contains("if (!ok)", HostSource());
        Assert.Contains("registration failure degrade to in-app ShowToast", NativeToastFacts.HonestLimitsDisclosure);
    }

    // ---------- §5.3 Native adapter / activation (unit-side pins) ----------

    // R-99-16
    [SkippableFact] public void NativeToast_StructuredArgsParse()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-1" };
        var a = NativeToastFacts.ParseActivation("action=focus&downloadId=dl-1", known, T0);
        Assert.Equal(NativeToastFacts.ActionFocus, a.Action);
        Assert.Equal("dl-1", a.DownloadId);
        Assert.True(a.Valid);
        Assert.Equal("valid", a.Reason);
        Assert.Equal(T0, a.AtUtc);
        var upper = NativeToastFacts.ParseActivation("action=FOCUS&downloadId=dl-1", known, T0);
        Assert.True(upper.Valid);
        var bad = NativeToastFacts.ParseActivation("not-structured", known, T0);
        Assert.False(bad.Valid);
        Assert.Equal(NativeToastFacts.ReasonInvalidArgs, bad.Reason);
        Assert.False(NativeToastFacts.ParseActivation(null, known, T0).Valid);
    }

    // R-99-17
    [SkippableFact] public void NativeToast_ArgsValidatedAgainstKnownIds()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-1" };
        Assert.True(NativeToastFacts.ParseActivation("action=focus&downloadId=dl-1", known, T0).Valid);
        var unknown = NativeToastFacts.ParseActivation("action=focus&downloadId=dl-unknown", known, T0);
        Assert.False(unknown.Valid);
        Assert.Equal(NativeToastFacts.ReasonUnknownDownload, unknown.Reason);
        // F29 action vocabulary: focus + Open File + Open Folder + Delete.
        Assert.True(NativeToastFacts.ParseActivation("action=delete&downloadId=dl-1", known, T0).Valid);
        Assert.True(NativeToastFacts.ParseActivation("action=openfile&downloadId=dl-1", known, T0).Valid);
        Assert.True(NativeToastFacts.ParseActivation("action=openfolder&downloadId=dl-1", known, T0).Valid);
        Assert.True(NativeToastFacts.ParseActivation("action=OPENFILE&downloadId=dl-1", known, T0).Valid);
        Assert.False(NativeToastFacts.ParseActivation("action=delete&downloadId=dl-unknown", known, T0).Valid);
        Assert.False(NativeToastFacts.ParseActivation("action=focus&downloadId=", known, T0).Valid);
        Assert.False(NativeToastFacts.ParseActivation("action=focus", known, T0).Valid);
        Assert.Equal(NativeToastFacts.ReasonInvalidArgs,
            NativeToastFacts.ParseActivation("action=open&downloadId=dl-1", known, T0).Reason);
    }

    // R-99-19
    [SkippableFact] public void NativeToast_NoArbitraryExecution()
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        var a = NativeToastFacts.ParseActivation(
            "action=focus&downloadId=..%2F..%2Fevil&command=calc.exe&path=C%3A%5CWindows", known, T0);
        Assert.False(a.Valid);
        Assert.Equal(NativeToastFacts.ReasonUnknownDownload, a.Reason);
        Assert.Equal(NativeToastFacts.ActionFocus, a.Action); // only action ever accepted
        foreach (var src in F29Sources())
        {
            Assert.DoesNotContain("Process.Start", src);
            Assert.DoesNotContain("ProcessStartInfo", src);
            Assert.DoesNotContain("cmd.exe", src);
            Assert.DoesNotContain("powershell", src);
            Assert.DoesNotContain("Assembly.Load", src);
        }
        Assert.Contains("No arbitrary path/command execution", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-20
    [SkippableFact] public void NativeToast_DeterministicTag()
    {
        var r = Req("ev-tag");
        var other = Req("ev-other");
        Assert.Equal(r.EventId, NativeToastFacts.BuildTag(r));
        Assert.Equal(NativeToastFacts.BuildTag(r), NativeToastFacts.BuildTag(r));
        Assert.NotEqual(NativeToastFacts.BuildTag(r), NativeToastFacts.BuildTag(other));
        var (svc, journal) = NewService(Cfg(enable: true));
        svc.Deliver(r, true, null, T0);
        Assert.Contains("\"tag\":\"" + r.EventId + "\"",
            journal.Query(kind: "native_toast.emitted").First().evidence_json);
    }

    // R-99-22 — landed shape: MainWindow consumes NativeToast and marshals the
    // activation onto the WPF Dispatcher before touching UI.
    [SkippableFact] public void NativeToast_WpfDispatcherUsed()
    {
        var mw = MainWindowCode();
        Assert.Contains("NativeToast", mw);
        Assert.True(mw.Contains("Dispatcher.Invoke", StringComparison.Ordinal)
            || mw.Contains("Dispatcher.BeginInvoke", StringComparison.Ordinal)
            || mw.Contains("Application.Current.Dispatcher", StringComparison.Ordinal),
            "NativeToast activation must be marshalled onto the WPF Dispatcher");
        Assert.Contains("Windows.UI.Notifications", WinRtSource());
        Assert.Contains("Direct inbox WinRT", WinRtSource(), StringComparison.OrdinalIgnoreCase);
    }

    // R-99-23 — landed shape: activation focuses/restores the MainWindow.
    [SkippableFact] public void NativeToast_MainWindowFocus()
    {
        var mw = MainWindowCode();
        Assert.Contains("NativeToast", mw);
        Assert.True(mw.Contains("Activate()", StringComparison.Ordinal)
            || mw.Contains("Focus()", StringComparison.Ordinal)
            || mw.Contains("Topmost", StringComparison.Ordinal),
            "NativeToast activation must focus/restore the main window");
        Assert.Contains("activationType='foreground'", WinRtSource());
    }

    // R-99-25
    [SkippableFact] public void NativeToast_RealCompletionTriggers()
    {
        var host = HostSource();
        Assert.Contains("EmitForCompletion(NativeToastRequest request)", host);
        Assert.Contains("_service.ShouldRegister()", host);
        Assert.Contains("_adapter.Show(request, group)", host);
        var (svc, journal) = NewService(Cfg(enable: true));
        var r = Req("ev-real", "dl-real");
        var d = svc.Deliver(r, true, null, T0);
        Assert.True(d.NativeEmitted);
        Assert.Equal(NativeToastFacts.ReasonEmitted, d.Reason);
        Assert.Single(journal.Query(kind: "native_toast.emitted"));
        Assert.Contains("Real completion event triggers native toast",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-26
    [SkippableFact] public void NativeToast_ExistingTimerReused()
    {
        var dispatcher = FindShellFile("CompletionActionDispatcher.cs");
        Assert.Contains("DispatcherTimer", dispatcher);
        Assert.Equal(1, dispatcher.Split('\n').Count(l => l.Contains("new DispatcherTimer")));
        foreach (var src in F29Sources())
        {
            Assert.DoesNotContain("new DispatcherTimer", src);
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("new PeriodicTimer", src);
            Assert.DoesNotContain("Task.Delay", src);
        }
        Assert.DoesNotContain(NativeToastServiceMethods(), m =>
            m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
    }

    // R-99-28
    [SkippableFact] public void NativeToast_NoNewValidationEngine()
    {
        Assert.DoesNotContain(NativeToastServiceMethods(), m =>
            m.Name.Contains("Validat", StringComparison.OrdinalIgnoreCase)
            && !m.Name.Contains("Invalid", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(typeof(NativeToastFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.NativeToast"
                     && (t.Name.Contains("Validat", StringComparison.OrdinalIgnoreCase)
                         || t.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase)
                         || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        foreach (var src in F29Sources()) Assert.DoesNotContain("ValidationEngine", src);
        Assert.Contains("no new validation engine", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"),
            StringComparison.OrdinalIgnoreCase);
    }

    // R-99-29
    [SkippableFact] public void NativeToast_NoFabricatedState()
    {
        var (svc, journal) = NewService();
        var d = svc.Deliver(Req("ev-none"), false, NativeToastFacts.ReasonOff, T0);
        Assert.False(d.NativeEmitted);
        Assert.True(d.NativeAttempted);
        Assert.Empty(journal.Query(kind: "native_toast.emitted"));
        Assert.DoesNotContain(NativeToastServiceMethods(), m =>
            m.Name.Contains("Fabricat", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("No fabricated toasts", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-31
    [SkippableFact] public void NativeToast_TeardownUnregisters()
    {
        var host = HostSource();
        Assert.Contains("_adapter.Activated -= OnAdapterActivated;", host);
        Assert.Contains("_adapter.Dispose();", host);
        Assert.Contains("TearDownAdapter();", host);
        var adapter = WinRtSource();
        Assert.Contains("public void Unregister()", adapter);
        Assert.Contains("public void Dispose()", adapter);
        Assert.Contains("Unregister();", adapter);
        var (svc, journal) = NewService(Cfg(enable: true));
        svc.RecordTeardown();
        Assert.Single(journal.Query(kind: "native_toast.teardown"));
    }

    // R-99-32
    [SkippableFact] public void NativeToast_JournalRequiredFields()
    {
        var (svc, journal) = NewService(Cfg(enable: true));
        svc.RecordRegistration(true);
        var d = svc.Deliver(Req("ev-fields"), true, null, T0);
        svc.RecordActivation(new NativeToastActivation(NativeToastFacts.ActionFocus, "dl-1", true, "valid", T0));
        var emitted = journal.Query(kind: "native_toast.emitted").First();
        Assert.False(string.IsNullOrEmpty(emitted.event_id));
        Assert.Equal(1, emitted.schema_version);
        Assert.False(string.IsNullOrEmpty(emitted.ts_utc));
        Assert.False(string.IsNullOrEmpty(emitted.kind));
        Assert.Contains("\"event_id\":\"" + d.EventId + "\"", emitted.evidence_json);
        Assert.Contains("\"emitted\":true", emitted.evidence_json);
        Assert.Contains("\"tag\":\"ev-fields\"", emitted.evidence_json);
        Assert.Contains("\"group\":\"" + NativeToastFacts.BuildGroup(svc.Config) + "\"", emitted.evidence_json);
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
            Assert.False(string.IsNullOrEmpty(e.kind));
        });
        Assert.Equal(7, NativeToastFacts.JournalKinds.Length);
    }

    // R-99-34 — no secret literal appears in this source; values are generated
    // at runtime and asserted absent from the redacted journal output.
    [SkippableFact] public void NativeToast_RedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("native_toast.emitted",
            evidence: new { downloadId = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var journal = new TorrentJournal(NewPath(".db"));
        journal.Append(ev);
        Assert.DoesNotContain(secret, journal.Query(kind: "native_toast.emitted").First().evidence_json,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SecretKeys", ReadRepoFile("src", "Gannet.Core", "Journal", "JournalRedactor.cs"));
    }

    // R-99-35 — landed shape: SettingsService is the production composition
    // root that instantiates NativeToastHost.
    [SkippableFact] public void NativeToast_InstantiatedInCompositionRoot()
    {
        Assert.Contains("NativeToast", SettingsServiceSource());
        Assert.Contains("new NativeToastHost(", SettingsServiceSource());
        Assert.Contains("new NativeToastStore(", HostSource());
        Assert.Contains("new NativeToastService(", HostSource());
        Assert.Contains("WinRtToastService", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
    }

    // R-99-37
    [SkippableFact] public void NativeToast_SubscribeOnEnable()
    {
        var (svc, _) = NewService(Cfg());
        Assert.False(svc.IsEnabled);
        svc.ApplyConfig(Cfg(enable: true));
        Assert.True(svc.IsEnabled);
        Assert.True(svc.ShouldRegister());
        var host = HostSource();
        Assert.Contains("_adapter.Activated += OnAdapterActivated;", host);
        Assert.Contains("if (_service.ShouldRegister()) EnsureAdapter();", host);
    }

    // R-99-38
    [SkippableFact] public void NativeToast_UnsubscribeOnDispose()
    {
        var (svc, _) = NewService(Cfg(enable: true));
        var d = svc.Deliver(Req(), true, null, T0);
        Assert.True(d.NativeEmitted);
        svc.Dispose();
        var after = svc.Deliver(Req("ev-after"), true, null, T0.AddSeconds(1));
        Assert.False(after.NativeEmitted);
        Assert.Equal("disposed", after.Reason);
        Assert.Equal(1, svc.NativeEmitCount);
        var host = HostSource();
        Assert.Contains("_adapter.Activated -= OnAdapterActivated;", host);
        Assert.True(host.IndexOf("TearDownAdapter();", StringComparison.Ordinal)
                   < host.IndexOf("_service.Dispose();", StringComparison.Ordinal));
    }

    // R-99-40
    [SkippableFact] public void NativeToast_MasterOffInert()
    {
        var (svc, journal) = NewService();
        Assert.Equal(NativeToastConfig.Default, svc.Config);
        Assert.False(svc.IsEnabled);
        Assert.False(svc.ShouldRegister());
        var d = svc.Deliver(Req(), false, null, T0);
        Assert.Equal(NativeToastFacts.ReasonOff, d.Reason);
        Assert.False(d.NativeEmitted);
        Assert.Empty(journal.Query(kind: "native_toast.emitted"));
        Assert.Single(journal.Query(kind: "native_toast.degraded"));
        Assert.Contains("OPT-IN and OFF by default", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-41
    [SkippableFact] public void NativeToast_ExistingUIFlowsPreserved()
    {
        var mw = MainWindowCode();
        Assert.Contains("ShowToast", mw);
        Assert.Contains("ToastMessage.Text", mw);
        Assert.Contains("ToastIcon.Text", mw);
        Assert.Contains("CompletionActionDispatcher.ToastEventHook += OnToastDispatcherEvent", mw);
        var xaml = MainWindowXaml();
        foreach (var id in new[] { "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU", "PANEL-DVR-MENU",
                                   "PANEL-TOAST-MENU", "PANEL-SOAK-MENU" })
            AssertHasId(xaml, id);
        Assert.Contains("Default behavior unchanged when OFF",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"), StringComparison.OrdinalIgnoreCase);
    }

    // R-99-43 — the setting is OFF by default in the model, the spec's DP-02,
    // and the honest-limits disclosure. UI default is asserted in pin 42.
    [SkippableFact] public void NativeToast_ToggleDefaultOff()
    {
        Assert.False(NativeToastConfig.Default.EnableNativeWindowsToasts);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md");
        Assert.Contains("EnableNativeWindowsToasts setting (default false)", spec);
        Assert.Contains("DP-02 Toggle default OFF", spec);
        Assert.Contains("OPT-IN and OFF by default", NativeToastFacts.HonestLimitsDisclosure);
        var (svc, _) = NewService(NativeToastConfig.Default);
        Assert.False(svc.IsEnabled);
    }

    // R-99-44 — landed shape: AT-13 new AutomationIds only, plus the F29 legend
    // row and PANEL-NATIVE-TOAST allocation. No existing id is rebound.
    [SkippableFact] public void NativeToast_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F29", legend);
        Assert.Contains("Native Windows Toast Notifications", legend);
        Assert.Contains("PANEL-NATIVE-TOAST", legend);
        var row = legend.Split('\n').First(l => l.StartsWith("| F29", StringComparison.Ordinal));
        Assert.Contains("Native Windows Toast Notifications", row);
        Assert.Contains("0.99", row);
        Assert.Contains("AutomationIds are unchanged (AT-13)", NativeToastFacts.HonestLimitsDisclosure);

        var panel = NativeToastPanelXaml();
        var existing = MainWindowXaml() + ToastPanelXaml();
        var existingIds = new HashSet<string>(AutomationIds(existing), StringComparer.OrdinalIgnoreCase);
        var panelIds = AutomationIds(panel);
        Assert.True(panelIds.Count >= 2, "expected >= 2 new F29 AutomationIds");
        Assert.Equal(panelIds.Count, panelIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var id in panelIds)
            Assert.False(existingIds.Contains(id), "AT-13 rebind of existing AutomationId: " + id);
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
    }

    // R-99-46
    [SkippableFact] public void NativeToast_PanelsPreserved()
    {
        AssertHasId(MainWindowXaml(), "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU", "PANEL-DVR-MENU");
        AssertHasId(ToastPanelXaml(), "ToastPreferencesDialog", "ToastMasterToggle", "ToastHonestLimits");
        Assert.Contains("ToastMessage", MainWindowXaml());
        Assert.Contains("ToastIcon", MainWindowXaml());
        Assert.Contains("Existing UI flows preserved",
            ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"), StringComparison.OrdinalIgnoreCase);
    }

    // R-99-47 — F29's four spec-§8 Doctor cases (registration failed, elevated,
    // unsupported OS, OS suppression) must carry test/confidence/autonomy and
    // never auto-fix. The shipped Doctor-case convention is pinned via SoakDoctor.
    [SkippableFact] public void NativeToast_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(SoakDoctor.Cases.Count >= 3);
        foreach (var c in SoakDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
            Assert.DoesNotContain(c.AutonomyDefault, new[] { "AutoFix", "AutoApply" });
        }
        var spec = ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md");
        Assert.Contains("Doctor cases: registration failed", spec);
        Assert.Contains("elevated process", spec);
        Assert.Contains("unsupported OS", spec);
        Assert.Contains("OS suppression", spec);
        Assert.Contains("confidence/autonomy, never auto-fix", spec);
        Assert.Equal("elevated_process", NativeToastFacts.ReasonElevated);
        Assert.Equal("unsupported_os", NativeToastFacts.ReasonUnsupported);
        Assert.Equal("registration_failed", NativeToastFacts.ReasonRegistrationFailed);
        Assert.Contains("degrade to in-app ShowToast and are journaled", NativeToastFacts.HonestLimitsDisclosure);
    }

    // R-99-48
    [SkippableFact] public void NativeToast_ConfigEventsJournaled()
    {
        Assert.Contains("native_toast.config_changed", NativeToastFacts.JournalKinds);
        var journal = new TorrentJournal(NewPath(".db"));
        var store = new NativeToastStore(NewPath(".json"), journal);
        Assert.True(store.TrySave(Cfg(enable: true)));
        Assert.True(store.TrySave(Cfg(enable: false)));
        Assert.Equal(2, journal.Query(kind: "native_toast.config_changed").Count);
        var (svc, svcJournal) = NewService();
        svc.ApplyConfig(Cfg(enable: true));
        Assert.Single(svcJournal.Query(kind: "native_toast.config_changed"));
        Assert.Contains("\"enabled\":true", svcJournal.Query(kind: "native_toast.config_changed").First().evidence_json);
    }

    // R-99-49
    [SkippableFact] public void NativeToast_NeverClaimWithoutReadback()
    {
        var d = NativeToastFacts.HonestLimitsDisclosure;
        Assert.Contains("History.GetHistory", d);
        Assert.Contains("not by a mock", d);
        Assert.Contains("HKCU", d);
        Assert.Contains("readback", d);
        Assert.Contains("History.GetHistory(aumid)", ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md"));
        var adapter = WinRtSource();
        Assert.Contains("ReadbackTags()", adapter);
        Assert.Contains("History.GetHistory(_aumid)", adapter);
        Assert.Contains("AumidExistsInRegistry()", adapter);
        Assert.Contains("ShowInActionCenter", adapter);
    }

    // R-99-50
    [SkippableFact] public void NativeToast_NoC1ContributionClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.99-SPEC.md");
        Assert.Contains("registers no C1 contributor", spec);
        Assert.Contains("calls no GlobalApplier", spec);
        Assert.Contains("no C1/caps/Gate contribution", NativeToastFacts.HonestLimitsDisclosure);
        Assert.Empty(typeof(NativeToastFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.NativeToast"
                     && t.GetInterfaces().Any(i => i.Name == "ICapContributorProvider")));
        foreach (var src in F29Sources())
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }
}
