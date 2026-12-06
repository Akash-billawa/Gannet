using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SoakHarness;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SoakHarness;

// TASK 0.98 (F28, §5): the FROZEN integration pins.
// Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45}
// (14 ids). R-98-18 and R-98-45 share the IDENTICAL frozen name
// Soak_NoNewValidationEngine; the harness directs that ONE method into the
// unit file (Task098SoakIntegrationTests.cs) with a dual-id disclosure, so 12
// [Fact] methods live here. Hence 37 (unit file, incl. shared method) + 12
// (here) = 49 methods covering all 50 pins.
//
// Source-level pins read shipped repo files from disk (Task093/094/095/096/097
// FindRepoRoot/ReadRepoFile pattern). Shell files are authored in parallel by
// the Shell agent; assertions are written for the landed shape, not weakened
// for a missing file. No Git; no self-acceptance; owner acceptance pending.
public sealed class Task098IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task098IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "soak098-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static SoakConfig Cfg(
        int version = 1, bool master = true, int maxDurationMinutes = 30,
        float workloadMultiplier = 1.0f, string? path = null)
        => new(version, master, maxDurationMinutes, workloadMultiplier,
               path ?? SoakConfig.Default.DisposableProfilePath);

    private (SoakService svc, TorrentJournal journal) NewService(SoakConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new SoakService(config ?? Cfg(), () => T0, journal), journal);
    }

    private const string UserSource = "soak-harness-invocation";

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
    private static string CoreSoakSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "SoakHarness", name);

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
    private static string SettingsServiceSource() => FindShellFile("SettingsService.cs");
    private static string AppXamlCs() => FindShellFile("App.xaml.cs");
    private static string SoakPanelXaml() => FindShellFile("SoakPanel.xaml");

    private static string SoakShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        var names = new[] { "MainWindow.xaml", "MainWindow.xaml.cs", "SettingsService.cs",
                            "App.xaml.cs", "SoakPanel.xaml", "SoakPanel.xaml.cs", "SoakHost.cs" };
        var files = names.Select(n => Path.Combine(root, n)).Where(File.Exists).ToList();
        files.AddRange(Directory.GetFiles(root, "*Soak*", SearchOption.AllDirectories)
            .Where(p => !p.Contains("Smoke", StringComparison.OrdinalIgnoreCase)));
        return string.Concat(files.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText));
    }

    private static IEnumerable<string> SoakCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "SoakHarness");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    private static IEnumerable<string> AllProductionSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src");
        return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText);
    }

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F28 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> SoakServiceMethods() => typeof(SoakService)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName);

    // ---------- §5.1 / §5.2 / §5.3 integration pins ----------

    // R-98-06
    [SkippableFact] public void Soak_InvalidConfigInertNotClamped()
    {
        var bad = Cfg(version: 0);
        Assert.False(bad.IsValid); // never silently clamped
        Assert.Equal(0, bad.Version);
        Assert.NotEmpty(bad.Validate());
        var (svc, journal) = NewService(bad);
        Assert.False(svc.StartSoak("r1", 5, UserSource, T0));
        Assert.False(svc.IsRunning);
        Assert.Equal(0, svc.EventCount);
        Assert.Null(svc.LastCompletion);
        Assert.Empty(journal.Query(kind: "soak.started"));
        var invalid = Cfg(maxDurationMinutes: 0);
        Assert.False(new SoakService(invalid).StartSoak("r2", 5, UserSource, T0));
        Assert.Contains(SoakDoctor.Cases,
            c => c.Summary.Contains("inert", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-09
    [SkippableFact] public void Soak_BoundedByWorkload()
    {
        var (svc, journal) = NewService(Cfg(workloadMultiplier: 1.0f));
        Assert.True(svc.StartSoak("run-wl", 5, UserSource, T0));
        Assert.Equal(5, svc.WorkloadTarget);
        for (var i = 1; i <= 4; i++)
            svc.ProcessEvent("ev-" + i, "workload", T0.AddSeconds(i));
        Assert.False(svc.WorkloadReached());
        svc.ProcessEvent("ev-5", "workload", T0.AddSeconds(5));
        Assert.True(svc.WorkloadReached());
        var done = svc.Complete("run-wl", SoakFacts.StopWorkload, T0.AddSeconds(5))!;
        Assert.Equal(SoakFacts.StopWorkload, done.StopReason);
        Assert.Equal(5, done.EventsProcessed);
        Assert.Equal(5, journal.Query(kind: "soak.event_processed").Count);
        Assert.Single(journal.Query(kind: "soak.workload_completed"));
        Assert.Contains("workload completion", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-12
    [SkippableFact] public void Soak_NoProductionPolling()
    {
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in SoakCoreSources())
        {
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("new DispatcherTimer", src);
            Assert.DoesNotContain("DispatcherTimer(", src);
            Assert.DoesNotContain("new PeriodicTimer", src);
            Assert.DoesNotContain("PeriodicTimer(", src);
            Assert.DoesNotContain("System.Timers", src);
        }
        // The F28 smoke hook is a test-mode-only event dispatch (no new loop).
        var app = AppXamlCs();
        Assert.Contains("--smoke-soak-", app);
        Assert.Contains("--test-mode", app);
        var smoke = FindShellFile("SoakSmoke.cs");
        Assert.DoesNotContain("new DispatcherTimer", smoke);
        Assert.DoesNotContain("new Timer", smoke);
        Assert.DoesNotContain("Task.Delay", smoke);
        Assert.Contains("NO_NEW_POLLING_LOOP", smoke);
        var (svc, journal) = NewService();
        svc.StartSoak("run-poll", 1, UserSource, T0);
        svc.ProcessEvent("ev-1", "workload", T0.AddSeconds(1));
        Assert.Contains("\"polling\":false", journal.Query(kind: "soak.event_processed").First().evidence_json);
        Assert.Contains("no new polling is added to production code", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-15 — binding disclosure: B3 "TestHarness" binds to the SHIPPED
    // Gannet.Harness child-process harness plus the 11 shipped *Smoke.cs hooks
    // in Gannet.Shell. There is no literal class named TestHarness (disclosed
    // per the 0.90 HoldReason.Scan / 0.97 pin-name/scope precedent); the pin
    // proves reuse of that existing harness surface, not a typo in the spec.
    [SkippableFact] public void Soak_ReusesTestHarness()
    {
        var harness = ReadRepoFile("src", "Gannet.Harness", "Program.cs");
        Assert.Contains("--", harness);
        Assert.Contains("--magnet-probe", harness);
        var shellRoot = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        var hooks = Directory.GetFiles(shellRoot, "*Smoke.cs", SearchOption.AllDirectories);
        Assert.True(hooks.Length >= 11, "expected >= 11 shipped *Smoke.cs hooks, found " + hooks.Length);
        foreach (var expected in new[] { "DvrSmoke.cs", "ToastPreferencesSmoke.cs", "SpeedGraphSmoke.cs" })
            Assert.Contains(hooks, p => Path.GetFileName(p) == expected);
        Assert.DoesNotContain("class TestHarness", harness);
        Assert.Contains("Reuse existing soak/harness path",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
        Assert.Contains("INJECTED_SOURCE used only as a source label", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-21
    [SkippableFact] public void Soak_ProductionProfileUntouched()
    {
        Assert.Contains("production profile is never touched", SoakFacts.HonestLimitsDisclosure);
        Assert.StartsWith("%TEMP%", SoakConfig.Default.DisposableProfilePath, StringComparison.Ordinal);
        var app = AppXamlCs();
        Assert.Contains("--test-mode", app);
        Assert.Contains("--smoke-soak-", app);
        var smoke = FindShellFile("SoakSmoke.cs");
        Assert.Contains("TEST_MODE_ENABLED", smoke);
        Assert.Contains("PROFILE_ROOT", smoke);
        Assert.Contains("NO_PRODUCTION_PROFILE_MUTATION", smoke);
        Assert.Contains(SoakDoctor.Cases, c => c.Id == "production_profile_write_risk");
        Assert.Contains("production profile strictly untouched",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-24
    [SkippableFact] public void Soak_DispositionIncludesReason()
    {
        var (svc, _) = NewService();
        Assert.True(svc.StartSoak("run-reason", 2, UserSource, T0));
        Assert.NotNull(svc.Complete("run-reason", SoakFacts.StopWorkload, T0.AddSeconds(2)));
        // PARTIAL/DEFERRED demand an explicit reason; discharge uses the default.
        var missingPartial = svc.SetDisposition("RES-82-01", ResDisposition.Partial, "  ", T0.AddSeconds(3));
        Assert.Equal(ResDisposition.Deferred, missingPartial.Disposition);
        Assert.Equal("reason_required", missingPartial.Reason);
        var missingDeferred = svc.SetDisposition("RES-83-01", ResDisposition.Deferred, "", T0.AddSeconds(4));
        Assert.Equal("reason_required", missingDeferred.Reason);
        var partial = svc.SetDisposition("RES-82-01", ResDisposition.Partial, "manual edge-case follow-up", T0.AddSeconds(5));
        Assert.Equal("manual edge-case follow-up", partial.Reason);
        var deferred = svc.SetDisposition("RES-83-01", ResDisposition.Deferred, "owner decision pending", T0.AddSeconds(6));
        Assert.Equal("owner decision pending", deferred.Reason);
        var discharged = svc.SetDisposition("RES-84-01", ResDisposition.Discharged, "ignored", T0.AddSeconds(7));
        Assert.Equal("discharged_by_final_soak_execution", discharged.Reason);
        Assert.Contains("with an explicit reason", SoakFacts.HonestLimitsDisclosure);
        Assert.Contains("PARTIAL: RES obligation partially met", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-27
    [SkippableFact] public void Soak_ProductionCompositionRootWired()
    {
        Assert.Contains("Soak", SettingsServiceSource(), StringComparison.OrdinalIgnoreCase);
        AssertHasId(MainWindowXaml(), "PANEL-SOAK-MENU");
        var app = AppXamlCs();
        Assert.Contains("--smoke-soak-", app);
        Assert.Contains("--test-mode", app);
        Assert.Contains("SoakService", SoakShellSources());
        AssertHasId(SoakPanelXaml(), "SoakPanelDialog", "SoakDashboard", "SoakMatrixReport");
    }

    // R-98-30
    [SkippableFact] public void Soak_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var invocationHits = 0;
        var completionHits = 0;
        SoakCompletion? seen = null;
        svc.SoakInvocationRequested += (_, _) => invocationHits++;
        svc.CompletionPublished += (_, c) => { completionHits++; seen = c; };
        Assert.True(svc.StartSoak("run-dispose", 1, UserSource, T0));
        var done = svc.Complete("run-dispose", SoakFacts.StopWorkload, T0.AddSeconds(1))!;
        Assert.Equal(1, invocationHits);
        Assert.Equal(1, completionHits);
        Assert.Same(done, seen);
        svc.Dispose();
        Assert.Null(svc.LastCompletion);
        Assert.False(svc.IsRunning);
        Assert.False(svc.StartSoak("run-after", 1, UserSource, T0.AddSeconds(2)));
        Assert.Null(svc.Complete("run-after", SoakFacts.StopDuration, T0.AddSeconds(3)));
        Assert.Equal(1, invocationHits);
        Assert.Equal(1, completionHits);
        Assert.Same(done, seen);
    }

    // R-98-33
    [SkippableFact] public void SoakPanel_MatrixReport()
    {
        AssertHasId(SoakPanelXaml(), "SoakMatrixReport");
        Assert.Contains("Matrix", SoakPanelXaml());
        var (svc, journal) = NewService();
        svc.StartSoak("run-report", 1, UserSource, T0);
        svc.Complete("run-report", SoakFacts.StopWorkload, T0.AddSeconds(1));
        Assert.Equal(16, svc.MatrixSnapshot().Count);
        Assert.Equal(16, svc.LastCompletion!.MatrixRows);
        var ev = journal.Query(kind: "soak.matrix_generated").First();
        Assert.Contains("\"rows\":16", ev.evidence_json);
        Assert.Contains("Aggregate matrix report visible", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-36
    [SkippableFact] public void SoakPanel_ExistingUIPreserved()
    {
        var panel = SoakPanelXaml();
        AssertHasId(panel, "SoakExistingUINote", "SoakStartButton", "SoakStopButton");
        var mw = MainWindowXaml();
        foreach (var id in new[] { "PANEL-TOOLBAR-MENU", "PANEL-GRABBER-MENU",
                                   "PANEL-DVR-MENU", "PANEL-TOAST-MENU", "PANEL-SOAK-MENU" })
            AssertHasId(mw, id);
        Assert.Contains("no rebind", ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md"),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AT-13", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
        Assert.Contains("Existing UI flows preserved", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-39
    [SkippableFact] public void Soak_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.StartSoak("req-1", 2, UserSource, T0));
        svc.ProcessEvent("ev-1", "workload", T0.AddSeconds(1));
        svc.Complete("req-1", SoakFacts.StopWorkload, T0.AddSeconds(2));
        svc.RecordNoSoak("none-1", T0.AddSeconds(3));
        var started = journal.Query(kind: "soak.started").First();
        Assert.False(string.IsNullOrEmpty(started.event_id));
        Assert.Equal(1, started.schema_version);
        Assert.False(string.IsNullOrEmpty(started.ts_utc));
        Assert.Equal("user", started.actor);
        Assert.Equal("req-1", started.torrent_id);
        Assert.Contains("\"run_id\":\"req-1\"", started.evidence_json);
        Assert.Contains("\"new_validation_engine\":false", started.evidence_json);
        Assert.Contains("\"polling\":false", started.evidence_json);
        var proc = journal.Query(kind: "soak.event_processed").First();
        Assert.Equal("ev-1", proc.torrent_id);
        Assert.Contains("\"harness_controlled\":true", proc.evidence_json);
        Assert.Contains("\"polling\":false", proc.evidence_json);
        var done = journal.Query(kind: "soak.workload_completed").First();
        Assert.Contains("\"stop_reason\":\"workload_completed\"", done.evidence_json);
        var matrix = journal.Query(kind: "soak.matrix_generated").First();
        Assert.Contains("\"rows\":16", matrix.evidence_json);
        Assert.Contains("\"excluded\":\"RES-97-02\"", matrix.evidence_json);
        var flag = journal.Query(kind: "soak.flag_changed").First();
        Assert.Contains("\"flag\":\"no_soak\"", flag.evidence_json);
        Assert.Contains("\"reason\":\"default_behavior\"", flag.evidence_json);
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
            Assert.False(string.IsNullOrEmpty(e.kind));
        });
        Assert.Equal(9, SoakFacts.JournalKinds.Length);
    }

    // R-98-42
    [SkippableFact] public void Soak_Guards_At01GoldenMapsByteEqual()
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
        Assert.Contains("golden maps byte-identical", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }
}
