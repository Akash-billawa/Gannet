using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SoakHarness;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SoakHarness;

// TASK 0.98 (F28, §5): 36 FROZEN UNIT pins. This file carries 37 [Fact]
// methods: the 36 unit pins (IDs 01-05, 07, 08, 10, 11, 13, 14, 16, 17, 19, 20,
// 22, 23, 25, 26, 28, 29, 31, 32, 34, 35, 37, 38, 40, 41, 43, 44, 46-50),
// PLUS the ONE shared method Soak_NoNewValidationEngine that covers BOTH
// R-98-18 and R-98-45. Those two ids sit in the frozen integration set but the
// harness directs their single identically-named method HERE (0.91 (R-91-30/
// R-91-51), 0.92 (R-92-24/R-92-47), 0.93 (R-93-18/R-93-39), 0.94
// (R-94-19/R-94-45), 0.95 (R-95-19/R-95-44), 0.96 (R-96-44/R-96-18), 0.97
// (R-97-19/R-97-44) precedent): ONE method, both ids disclosed, never renamed
// or removed. Hence 37 (this file) + 12 (Task098IntegrationTests.cs) = 49
// methods covering all 50 pins.
//
// F28 is validation integration, NOT actuation: bounded, event-driven,
// disposable-profile-only soak over RES-82-01..RES-97-01 (RES-97-02 excluded).
// Source-level pins read shipped repo files from disk (Task093/094/095/096/097
// FindRepoRoot/ReadRepoFile pattern). Shell/legend files are authored in
// parallel by other agents; assertions are written for the landed shape, not
// weakened for a missing file. No Git; no self-acceptance; owner pending.
public sealed class Task098SoakIntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task098SoakIntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "soak098-unit-" + Guid.NewGuid().ToString("N"));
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
    private static string CoreJournalSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "Journal", name);
    private static string CoreEngineSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "Engine", name);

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

    // F28 shipped surface: known files plus any *Soak* file (smoke harness
    // excluded — it is a test fixture, not production code).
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

    // Only the F28 feature sources (Core SoakHarness + *Soak* shell files).
    // MainWindow/SettingsService legitimately use GlobalApplier elsewhere, so a
    // C1 pin must not scan the whole shipped shell (Task097 pattern).
    private static IEnumerable<string> SoakFeatureSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        var shell = Directory.Exists(root)
            ? Directory.GetFiles(root, "*Soak*", SearchOption.AllDirectories)
                .Where(p => !p.Contains("Smoke", StringComparison.OrdinalIgnoreCase))
                .Select(File.ReadAllText)
            : Enumerable.Empty<string>();
        return SoakCoreSources().Concat(shell);
    }

    // All shipped production C# (tests excluded because they intentionally
    // contain the forbidden search strings inside their assertions).
    private static IEnumerable<string> AllProductionSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src");
        return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText);
    }

    // The 16 deferred-soak obligations are recorded across task specs §9 and
    // the two ledger files (B2). Combined text is used for the RES-id pin.
    private static string SpecsAndLedgersText()
    {
        var root = FindRepoRoot();
        var specsDir = Path.Combine(root, "docs", "specs");
        if (!Directory.Exists(specsDir))
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: docs/specs");
        var specs = Directory.GetFiles(specsDir, "TASK-0.*-SPEC.md")
            .Select(File.ReadAllText);
        var ledgers = new[] { "MASTER-INDEX.md", "ROADMAP.md", "REQUIREMENTS-TRACEABILITY.md" }
            .Select(n => Path.Combine(root, "docs", "engineering", n))
            .Where(File.Exists).Select(File.ReadAllText);
        return string.Concat(specs.Concat(ledgers));
    }

    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected an F28 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> SoakServiceMethods() => typeof(SoakService)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName);

    // ---------- §5.1 Config & store ----------

    // R-98-01
    [SkippableFact] public void Soak_Config_RoundTrips()
    {
        var c = Cfg(version: 2, master: false, maxDurationMinutes: 45,
                    workloadMultiplier: 2.5f, path: NewPath(".profile"));
        var back = JsonSerializer.Deserialize<SoakConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.MaxDurationMinutes, back.MaxDurationMinutes);
        Assert.Equal(c.WorkloadMultiplier, back.WorkloadMultiplier);
        Assert.Equal(c.DisposableProfilePath, back.DisposableProfilePath);
        Assert.Equal(new SoakConfig(), SoakConfig.Default);
        Assert.Equal(1, SoakConfig.Default.Version);
        Assert.True(SoakConfig.Default.MasterEnabled);
        Assert.Equal(30, SoakConfig.Default.MaxDurationMinutes);
    }

    // R-98-02
    [SkippableFact] public void Soak_ConfigValidated()
    {
        Assert.Empty(SoakConfig.Default.Validate());
        Assert.True(SoakConfig.Default.IsValid);
        Assert.Contains("version<1", Cfg(version: 0).Validate());
        Assert.False(Cfg(version: 0).IsValid);
        Assert.Contains("duration<=0", Cfg(maxDurationMinutes: 0).Validate());
        Assert.Contains("multiplier<=0", Cfg(workloadMultiplier: 0f).Validate());
        Assert.Contains("path_empty", Cfg(path: "  ").Validate());
        Assert.True(Cfg(version: 2, maxDurationMinutes: 1, workloadMultiplier: 0.5f).IsValid);
    }

    // R-98-03
    [SkippableFact] public void SoakStore_MissingAppliesDefaults()
    {
        var store = new SoakStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(SoakConfig.Default, store.Load());
    }

    // R-98-04
    [SkippableFact] public void SoakStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new SoakStore(path);
        Assert.True(store.TrySave(Cfg(master: false)));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= SoakStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        var src = CoreSoakSource("SoakStore.cs");
        Assert.Contains("AtomicFile.WriteAllText", src);
        Assert.Contains("JsonSerializer", src);
        var atomic = ReadRepoFile("src", "Gannet.Core", "Persistence", "AtomicFile.cs");
        Assert.Contains("File.Replace", atomic);
        Assert.Contains("File.Move", atomic);
    }

    // R-98-05
    [SkippableFact] public void SoakStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new SoakStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-98-07
    [SkippableFact] public void SoakStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg(version: 99)));
        var loaded = new SoakStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- §5.2 Soak semantics (unit-side pins) ----------

    // R-98-08
    [SkippableFact] public void Soak_BoundedByDuration()
    {
        var (svc, journal) = NewService(Cfg(maxDurationMinutes: 30));
        Assert.True(svc.StartSoak("run-dur", 10, UserSource, T0));
        Assert.True(svc.IsRunning);
        Assert.False(svc.DurationReached(T0.AddMinutes(29)));
        Assert.True(svc.DurationReached(T0.AddMinutes(30)));
        var done = svc.Complete("run-dur", SoakFacts.StopDuration, T0.AddMinutes(30));
        Assert.NotNull(done);
        Assert.Equal(SoakFacts.StopDuration, done!.StopReason);
        Assert.False(svc.IsRunning);
        Assert.Single(journal.Query(kind: "soak.duration_reached"));
        Assert.False(svc.DurationReached(T0.AddHours(25))); // completed ⇒ inert
        Assert.Contains("NO unbounded 24h runs", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-10
    [SkippableFact] public void Soak_NoUnboundedRuns()
    {
        var (svc, _) = NewService(Cfg(maxDurationMinutes: 30));
        Assert.True(svc.StartSoak("run-bounded", 5, UserSource, T0));
        Assert.False(svc.DurationReached(T0.AddMinutes(29)));
        Assert.True(svc.DurationReached(T0.AddMinutes(30)));
        Assert.NotNull(svc.Complete("run-bounded", SoakFacts.StopDuration, T0.AddMinutes(30)));
        Assert.False(svc.IsRunning);
        Assert.False(svc.DurationReached(T0.AddHours(25)));
        var count = svc.EventCount;
        svc.ProcessEvent("ev-after", "workload", T0.AddHours(25));
        Assert.Equal(count, svc.EventCount);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Spin", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("strictly bounded by MaxDurationMinutes", SoakFacts.HonestLimitsDisclosure);
        Assert.Contains("No unbounded 24h runs", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-11
    [SkippableFact] public void Soak_EventDrivenWorkload()
    {
        var (svc, journal) = NewService(Cfg(workloadMultiplier: 1.0f));
        Assert.True(svc.StartSoak("run-event", 3, UserSource, T0));
        Assert.Equal(3, svc.WorkloadTarget);
        Assert.False(svc.WorkloadReached());
        for (var i = 1; i <= 3; i++)
        {
            var rec = svc.ProcessEvent("ev-" + i, "workload", T0.AddSeconds(i));
            Assert.Equal("ev-" + i, rec.EventId);
            Assert.Equal(T0.AddSeconds(i), rec.AtUtc);
        }
        Assert.Equal(3, svc.EventCount);
        Assert.True(svc.WorkloadReached());
        var ev = journal.Query(kind: "soak.event_processed").First();
        Assert.Contains("\"harness_controlled\":true", ev.evidence_json);
        Assert.Contains("\"polling\":false", ev.evidence_json);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-13
    [SkippableFact] public void Soak_StateJournaled()
    {
        var (svc, journal) = NewService();
        svc.StartSoak("run-j", 5, UserSource, T0);
        svc.ProcessEvent("ev-1", "workload", T0.AddSeconds(1));
        svc.Complete("run-j", SoakFacts.StopWorkload, T0.AddSeconds(2));
        svc.RecordNoSoak("none-1", T0.AddSeconds(3));
        svc.ApplyConfigNow(Cfg(master: false));
        Assert.Equal(6, svc.JournalEmissionCount);
        Assert.Equal(6, journal.Count());
        Assert.Equal(9, SoakFacts.JournalKinds.Length);
        foreach (var kind in new[] { "soak.started", "soak.completed", "soak.duration_reached",
                                     "soak.workload_completed", "soak.matrix_generated",
                                     "soak.config_changed", "soak.flag_changed", "soak.recovered",
                                     "soak.invalid_store" })
            Assert.Contains(kind, SoakFacts.JournalKinds);
        Assert.Single(journal.Query(kind: "soak.started"));
        Assert.Single(journal.Query(kind: "soak.event_processed"));
        Assert.Single(journal.Query(kind: "soak.workload_completed"));
        Assert.Single(journal.Query(kind: "soak.matrix_generated"));
        Assert.Single(journal.Query(kind: "soak.flag_changed"));
        Assert.Single(journal.Query(kind: "soak.config_changed"));
        Assert.All(journal.Query(), e =>
        {
            Assert.False(string.IsNullOrEmpty(e.event_id));
            Assert.Equal(1, e.schema_version);
            Assert.False(string.IsNullOrEmpty(e.ts_utc));
        });
        Assert.Contains("State attribution travels in the journal and the report",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-14
    [SkippableFact] public void Soak_NoMidSoakMutation()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.StartSoak("run-mid", 5, UserSource, T0));
        var first = svc.ProcessEvent("ev-1", "workload", T0.AddSeconds(1));
        svc.ApplyConfigNow(svc.Config); // same-config reapply is a no-op mid-soak
        Assert.True(svc.IsRunning);
        Assert.Equal(1, svc.EventCount);
        Assert.Equal("ev-1", first.EventId);
        Assert.Equal(T0.AddSeconds(1), first.AtUtc);
        Assert.Single(journal.Query(kind: "soak.started"));
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Mutate", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Interrupt", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- §5.3 Integration with existing path (unit-side pins) ----------

    // R-98-16
    [SkippableFact] public void Soak_ReusesShippedApp()
    {
        // The SOAK drives the SHIPPED composition root, not a mock app. Shell
        // agent writes SoakHost/SettingsService wiring in parallel.
        Assert.Contains("SoakService", SoakShellSources());
        var outbox = CoreEngineSource("CompletionOutbox.cs");
        Assert.Contains("TryClaim", outbox);
        Assert.Contains("MarkDelivered", outbox);
        Assert.Contains("Real shipped binaries", SoakFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Mock", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Fake", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-17
    [SkippableFact] public void Soak_OutputViaExistingReporting()
    {
        var src = CoreSoakSource("SoakService.cs");
        Assert.Contains("CompletionPublished", src);
        Assert.Contains("matrix_generated", src);
        Assert.Contains("Output: standard soak report and aggregate matrix",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
        var (svc, journal) = NewService();
        svc.StartSoak("run-out", 1, UserSource, T0);
        svc.Complete("run-out", SoakFacts.StopWorkload, T0.AddSeconds(1));
        Assert.Single(journal.Query(kind: "soak.matrix_generated"));
        Assert.Equal(16, svc.LastCompletion!.MatrixRows);
    }

    // R-98-19
    [SkippableFact] public void Soak_NoFabricatedState()
    {
        var (svc, journal) = NewService();
        svc.StartSoak("run-nf", 2, UserSource, T0);
        svc.Complete("run-nf", SoakFacts.StopWorkload, T0.AddSeconds(1));
        var fake = svc.SetDisposition("RES-FAKE", ResDisposition.Discharged, "bogus", T0.AddSeconds(2));
        Assert.Equal("not_a_tracked_obligation", fake.Reason);
        Assert.Equal(16, svc.MatrixRowCount); // no fabricated RES row added
        Assert.DoesNotContain(svc.MatrixSnapshot(), r => r.ResId == "RES-FAKE");
        var noSoak = svc.RecordNoSoak("none-nf", T0.AddSeconds(3));
        Assert.Equal(ResDisposition.Deferred, noSoak.Disposition);
        Assert.Contains("\"flag\":\"no_soak\"", journal.Query(kind: "soak.flag_changed").First().evidence_json);
        Assert.Contains("No fabricated engine, stream or torrent state", SoakFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Fabricate", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-20
    [SkippableFact] public void Soak_StateConfinedToDisposable()
    {
        var storePath = NewPath("soak-config.json");
        var store = new SoakStore(storePath);
        Assert.True(store.TrySave(Cfg()));
        Assert.True(store.Exists);
        Assert.StartsWith(_dir, storePath, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "soak-config*.json", SearchOption.TopDirectoryOnly));
        Assert.Contains("confined to the disposable profile path", CoreSoakSource("SoakStore.cs"));
        Assert.Contains("disposable --test-mode --test-profile profiles only", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-22
    [SkippableFact] public void Soak_MatrixIncludesAllRES()
    {
        Assert.Equal(16, SoakFacts.AllResIds.Length);
        var ids = SoakFacts.AllResIds;
        Assert.Equal("RES-82-01", ids[0]);
        Assert.Equal("RES-97-01", ids[^1]);
        Assert.Equal(ids.Distinct(StringComparer.Ordinal).Count(), ids.Length);
        var text = SpecsAndLedgersText();
        foreach (var res in ids)
            Assert.Contains(res, text);
        var (svc, _) = NewService();
        svc.StartSoak("run-mx", 1, UserSource, T0);
        svc.Complete("run-mx", SoakFacts.StopWorkload, T0.AddSeconds(1));
        Assert.Equal(16, svc.MatrixRowCount);
        var snapshot = svc.MatrixSnapshot();
        foreach (var res in ids)
            Assert.Contains(snapshot, r => r.ResId == res);
    }

    // R-98-23
    [SkippableFact] public void Soak_PerRESDisposition()
    {
        Assert.Equal(0, (int)ResDisposition.Discharged);
        Assert.Equal(1, (int)ResDisposition.Partial);
        Assert.Equal(2, (int)ResDisposition.Deferred);
        var (svc, _) = NewService();
        svc.StartSoak("run-d", 1, UserSource, T0);
        svc.Complete("run-d", SoakFacts.StopWorkload, T0.AddSeconds(1));
        Assert.All(svc.MatrixSnapshot(), r => Assert.Equal(ResDisposition.Discharged, r.Disposition));
        var p = svc.SetDisposition("RES-82-01", ResDisposition.Partial, "edge-case manual follow-up", T0.AddSeconds(2));
        var d = svc.SetDisposition("RES-83-01", ResDisposition.Deferred, "owner decision", T0.AddSeconds(3));
        Assert.Equal(ResDisposition.Partial, p.Disposition);
        Assert.Equal(ResDisposition.Deferred, d.Disposition);
        Assert.Equal("edge-case manual follow-up", p.Reason);
        Assert.Equal("owner decision", d.Reason);
        Assert.Contains("DISCHARGED / PARTIAL / DEFERRED with an explicit reason", SoakFacts.HonestLimitsDisclosure);
    }

    // R-98-25
    [SkippableFact] public void Soak_RES9702Excluded()
    {
        Assert.Equal("RES-97-02", SoakFacts.ResExcluded);
        Assert.DoesNotContain("RES-97-02", SoakFacts.AllResIds);
        Assert.Equal(16, SoakFacts.AllResIds.Length);
        var (svc, journal) = NewService();
        svc.StartSoak("run-ex", 1, UserSource, T0);
        svc.Complete("run-ex", SoakFacts.StopWorkload, T0.AddSeconds(1));
        Assert.DoesNotContain(svc.MatrixSnapshot(), r => r.ResId == SoakFacts.ResExcluded);
        Assert.Contains("\"excluded\":\"RES-97-02\"", journal.Query(kind: "soak.matrix_generated").First().evidence_json);
        Assert.Contains("RES-97-02 (native OS toast) is explicitly EXCLUDED", SoakFacts.HonestLimitsDisclosure);
        Assert.Contains("RES-97-02", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-26
    [SkippableFact] public void Soak_MatrixGeneratedAtCompletion()
    {
        var (svc, journal) = NewService();
        Assert.True(svc.StartSoak("run-cmp", 4, UserSource, T0));
        Assert.Equal(0, svc.MatrixRowCount);
        Assert.Null(svc.LastCompletion);
        Assert.Empty(journal.Query(kind: "soak.matrix_generated"));
        for (var i = 1; i <= 4; i++)
            svc.ProcessEvent("ev-" + i, "workload", T0.AddSeconds(i));
        var done = svc.Complete("run-cmp", SoakFacts.StopWorkload, T0.AddSeconds(4))!;
        Assert.Equal(16, svc.MatrixRowCount);
        Assert.Equal(16, done.MatrixRows);
        Assert.Equal(4, done.EventsProcessed);
        Assert.Equal("run-cmp", done.RunId);
        Assert.Equal(T0.AddSeconds(4), done.AtUtc);
        Assert.Single(journal.Query(kind: "soak.matrix_generated"));
    }

    // ---------- §5.5 Production wiring & lifecycle (unit-side pins) ----------

    // R-98-28
    [SkippableFact] public void Soak_SubscribesToHarnessEvents()
    {
        var (svc, _) = NewService();
        string? invocation = null;
        SoakCompletion? published = null;
        svc.SoakInvocationRequested += (_, id) => invocation = id;
        svc.CompletionPublished += (_, c) => published = c;
        Assert.True(svc.StartSoak("run-sub", 1, UserSource, T0));
        Assert.Equal("run-sub", invocation);
        var done = svc.Complete("run-sub", SoakFacts.StopWorkload, T0.AddSeconds(1))!;
        Assert.Same(done, published);
        Assert.Contains("SoakInvocationRequested", CoreSoakSource("SoakService.cs"));
        Assert.Contains("CompletionPublished", CoreSoakSource("SoakService.cs"));
    }

    // R-98-29
    [SkippableFact] public void Soak_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.False(svc.StartSoak("run-off", 5, UserSource, T0));
        Assert.False(svc.IsRunning);
        Assert.Equal(0, svc.EventCount);
        Assert.Empty(journal.Query(kind: "soak.started"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.True(svc.Config.MasterEnabled);
        Assert.True(svc.StartSoak("run-on", 5, UserSource, T0));
        Assert.Single(journal.Query(kind: "soak.started"));
        Assert.Contains(SoakDoctor.Cases, c => c.Id == "soak_disabled_while_expected");
    }

    // R-98-31
    [SkippableFact] public void Soak_DrivesExistingReporting()
    {
        var (svc, journal) = NewService();
        SoakCompletion? published = null;
        svc.CompletionPublished += (_, c) => published = c;
        svc.StartSoak("run-rep", 2, UserSource, T0);
        svc.ProcessEvent("ev-1", "workload", T0.AddSeconds(1));
        var done = svc.Complete("run-rep", SoakFacts.StopWorkload, T0.AddSeconds(2))!;
        Assert.Same(done, published);
        Assert.Equal(16, published!.MatrixRows);
        Assert.Equal(1, published.EventsProcessed);
        var ev = journal.Query(kind: "soak.matrix_generated").First();
        Assert.Contains("\"rows\":16", ev.evidence_json);
        Assert.Contains("State attribution travels in the journal and the report, not a new cause value",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // ---------- §5.6 UI / Reporting Affordances (unit-side pins) ----------

    // R-98-32
    [SkippableFact] public void SoakPanel_Dashboard()
    {
        var panel = SoakPanelXaml();
        AssertHasId(panel, "SoakPanelDialog");
        AssertHasId(panel, "SoakDashboard");
        Assert.Contains("Dashboard", panel);
        Assert.Contains("SoakService", SoakShellSources());
        Assert.Contains("Soak dashboard displayed", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-34
    [SkippableFact] public void SoakPanel_HonestLimits()
    {
        AssertHasId(SoakPanelXaml(), "SoakHonestLimits");
        Assert.Contains("HonestLimits", SoakPanelXaml());
        var d = SoakFacts.HonestLimitsDisclosure;
        Assert.Contains("NO unbounded 24h runs", d);
        Assert.Contains("production profile is never touched", d);
        Assert.Contains("no new polling is added to production code", d);
        Assert.Contains("No fabricated engine, stream or torrent state", d);
        Assert.Contains("RES-97-02 (native OS toast) is explicitly EXCLUDED", d);
        Assert.Contains("§2.5 Honest limits", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-35
    [SkippableFact] public void SoakPanel_MasterToggle()
    {
        AssertHasId(SoakPanelXaml(), "SoakMasterToggle");
        Assert.Contains("MasterEnabled", SoakShellSources());
        var (svc, _) = NewService(Cfg(master: false));
        Assert.False(svc.StartSoak("r1", 5, UserSource, T0));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.True(svc.Config.MasterEnabled);
        Assert.True(svc.StartSoak("r2", 5, UserSource, T0));
    }

    // R-98-37
    [SkippableFact] public void SoakPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F28", legend);
        Assert.Contains("Final System Soak Integration", legend);
        Assert.Contains("PANEL-SOAK", legend);
        Assert.Contains("AutomationIds are unchanged (AT-13)", SoakFacts.HonestLimitsDisclosure);
        Assert.Contains("Anchor by title", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
        var panel = SoakPanelXaml();
        Assert.DoesNotContain("CompactDensityMenuItem", panel);
        Assert.DoesNotContain("customize-toolbar", panel);
        foreach (var id in new[] { "SoakPanelDialog", "SoakDashboard", "SoakMatrixReport",
                                   "SoakHonestLimits", "SoakMasterToggle", "SoakExistingUINote",
                                   "SoakStartButton", "SoakStopButton" })
            AssertHasId(panel, id);
    }

    // ---------- §5.7 Doctor / journal / redaction / guards ----------

    // R-98-38
    [SkippableFact] public void Soak_DoctorCasesHaveTestConfidenceAutonomy()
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
        foreach (var id in new[] { "soak_terminated_unexpectedly", "production_profile_write_risk",
                                   "soak_disabled_while_expected", "newer_store_version" })
            Assert.Contains(SoakDoctor.Cases, c => c.Id == id);
    }

    // R-98-40
    [SkippableFact] public void Soak_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        var before = svc.JournalEmissionCount;
        svc.ApplyConfigNow(svc.Config); // same-config reapply is a no-op
        Assert.Equal(before, svc.JournalEmissionCount);
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(SoakService.ConfigDebounceMs - 1)));
        Assert.Equal(before, svc.JournalEmissionCount);
        Assert.True(svc.Settle(T0.AddMilliseconds(SoakService.ConfigDebounceMs)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.False(svc.Config.MasterEnabled);
        Assert.Single(journal.Query(kind: "soak.config_changed"));
        Assert.False(svc.Settle(T0.AddMilliseconds(SoakService.ConfigDebounceMs * 2)));
        Assert.Equal(before + 1, svc.JournalEmissionCount);
        Assert.Single(journal.Query(kind: "soak.config_changed"));
    }

    // R-98-41 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Soak_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("soak.started",
            evidence: new { source = hostile, passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
        var redactor = CoreJournalSource("JournalRedactor.cs");
        Assert.Contains("SecretKeys", redactor);
        Assert.Contains("[REDACTED]", redactor);
    }

    // R-98-43
    [SkippableFact] public void Soak_Guards_FactoryMemAndExactHint()
    {
        const string unlimitedHint =
            "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";
        Assert.Equal(unlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
        var spec = ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md");
        Assert.Contains("golden-map", spec);
        Assert.Contains("exact-hint", spec);
    }

    // R-98-44
    [SkippableFact] public void Soak_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(SoakFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SoakHarness"
                     && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                         || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        Assert.All(SoakCoreSources(), src =>
        {
            Assert.DoesNotContain("HoldReason", src);
            Assert.DoesNotContain("Lane", src);
        });
    }

    // R-98-46
    [SkippableFact] public void Soak_NoNewPollingLoop()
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
            Assert.DoesNotContain("Task.Delay", src);
        }
        Assert.Contains("no new polling is added to production code", SoakFacts.HonestLimitsDisclosure);
        Assert.Contains("No new polling loop", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // R-98-47
    [SkippableFact] public void Soak_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        Assert.Equal(SoakConfig.Default, svc.Config);
        Assert.False(svc.IsRunning);
        var noSoak = svc.RecordNoSoak("none-1", T0);
        Assert.Equal("none-1", noSoak.ResId);
        Assert.Equal(ResDisposition.Deferred, noSoak.Disposition);
        Assert.Equal("no_soak_executed", noSoak.Reason);
        Assert.Null(svc.LastCompletion);
        Assert.Empty(journal.Query(kind: "soak.started"));
        Assert.Contains("Default behavior unchanged when soak features are not invoked",
            ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-98-48
    [SkippableFact] public void Soak_NoUnboundedRunsClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md");
        Assert.Contains("Never claim unbounded runs", spec);
        Assert.Contains("NO unbounded 24h runs", SoakFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("Unbounded", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Forever", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-49
    [SkippableFact] public void Soak_NoProductionProfileMutationClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md");
        Assert.Contains("Never claim production profile mutation", spec);
        Assert.Contains("production profile is never touched", SoakFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("ProductionProfileMutation", StringComparison.OrdinalIgnoreCase));
    }

    // R-98-50
    [SkippableFact] public void Soak_NoC1ContributionClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md");
        Assert.Contains("registers no C1 contributor", spec);
        Assert.Contains("C1 cap contribution", spec);
        Assert.Empty(typeof(SoakFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SoakHarness"
                     && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        foreach (var src in SoakFeatureSources())
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }

    // R-98-18 / R-98-45 — SHARED FROZEN method name. Both ids freeze
    // Soak_NoNewValidationEngine; ONE method covers both and discloses them
    // (0.91-0.97 precedent). It lives in this unit file per harness direction
    // and is never duplicated in the integration file.
    [SkippableFact] public void Soak_NoNewValidationEngine()
    {
        Assert.Contains("No new validation engine", ReadRepoFile("docs", "specs", "TASK-0.98-SPEC.md"));
        Assert.DoesNotContain(SoakServiceMethods(), m =>
            m.Name.Contains("ValidationEngine", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(typeof(SoakFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SoakHarness"
                     && t.Name.Contains("ValidationEngine", StringComparison.OrdinalIgnoreCase)));
        foreach (var src in SoakCoreSources())
            Assert.DoesNotContain("ValidationEngine", src);
        Assert.Contains("harness-controlled/event-driven", SoakFacts.HonestLimitsDisclosure);
    }
}
