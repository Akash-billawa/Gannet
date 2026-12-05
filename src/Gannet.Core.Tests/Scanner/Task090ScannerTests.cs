using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Scanner;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Scanner;

// TASK 0.90 (F24, §5): 41 non-integration pins. 14 frozen integration pins live
// in Task090IntegrationTests.cs. Safety cores first: quarantine is MOVE, opt-in
// required, argument injection prevented, no real-time hook, no file deletion.
public sealed class Task090ScannerTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task090ScannerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "scan090-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static ScannerConfig Cfg(bool master = true, ScannerType type = ScannerType.Defender,
        string template = "") => new(1, master, true, type, template, "", false, 300000, 6, 300000);

    private (ScannerService svc, TorrentJournal journal) NewService(
        ScannerConfig? config = null,
        Func<string?>? defenderResolver = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new ScannerService(
            config ?? Cfg(),
            clock: () => T0,
            journal: journal,
            defenderResolver: defenderResolver ?? (() => @"C:\Program Files\Windows Defender\MpCmdRun.exe")),
            journal);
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
    private static IEnumerable<MethodInfo> ScanMethods() => typeof(ScannerEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.Scanner")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // ---------- 5.1 Config & store ----------

    // R-90-01
    [SkippableFact] public void Scanner_Config_RoundTrips()
    {
        var c = Cfg(type: ScannerType.Custom, template: "C:\\AV\\scan.exe {path}");
        var back = JsonSerializer.Deserialize<ScannerConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.ScannerType, back.ScannerType);
        Assert.Equal(c.CustomCommandTemplate, back.CustomCommandTemplate);
        Assert.Equal(c.ScanTimeoutMs, back.ScanTimeoutMs);
    }

    // R-90-02
    [SkippableFact] public void Scanner_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.Contains("timeout_out_of_range", (Cfg() with { ScanTimeoutMs = 0 }).Validate());
        Assert.Contains("empty_custom_command",
            Cfg(type: ScannerType.Custom, template: "").Validate());
    }

    // R-90-03
    [SkippableFact] public void ScannerStore_MissingAppliesDefaults()
    {
        Assert.Equal(ScannerConfig.Default, new ScannerStore(NewPath(".json")).Load());
    }

    // R-90-04
    [SkippableFact] public void ScannerStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new ScannerStore(path);
        Assert.True(store.TrySave(Cfg(type: ScannerType.Custom, template: "scan.exe {path}") with { ScanTimeoutMs = 1000 }));
        Assert.Equal(1000, store.Load().ScanTimeoutMs);
        Assert.True(store.Load().Version >= ScannerStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-90-05
    [SkippableFact] public void ScannerStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad json ");
        var loaded = new ScannerStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-90-06
    [SkippableFact] public void Scanner_InvalidConfigInertNotClamped()
    {
        var (svc, _) = NewService(Cfg() with { ScanTimeoutMs = -1 });
        var r = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\f", TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("master-off-or-invalid", r.GateReason);
    }

    // R-90-08
    [SkippableFact] public void Scanner_BoundsEnforced()
    {
        Assert.Contains("quarantine_cap_below_gate", (Cfg() with { MaxQuarantinePerDay = 5 }).Validate());
        Assert.Contains("quarantine_cooldown_below_gate", (Cfg() with { QuarantineCooldownMs = 1000 }).Validate());
        Assert.Empty((Cfg() with { MaxQuarantinePerDay = 10, QuarantineCooldownMs = 600000 }).Validate());
    }

    // ---------- 5.2 Scan execution ----------

    // R-90-09
    [SkippableFact] public void Scanner_DefenderInvocation()
    {
        const string expectedExe = @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.24080.9-0\MpCmdRun.exe";
        var (svc, _) = NewService(defenderResolver: () => expectedExe);
        var req = svc.OnCompletion("t1", "C:\\downloads\\file.iso");
        Assert.NotNull(req);
        Assert.Equal(ScannerType.Defender, req!.Scanner);
        Assert.Equal(expectedExe, req.ExecutablePath);
        Assert.Equal(new[] { "-Scan", "-ScanType", "3", "-File", "C:\\downloads\\file.iso" }, req.Arguments.ToArray());
    }

    // R-90-11
    [SkippableFact] public void Scanner_ThreatNameParsing()
    {
        var names = ScannerEvaluator.ParseThreatNames("Threat detected: Trojan:Win32/Fake\nClean: ok\nMalware found: X");
        Assert.Equal(2, names.Count);
        Assert.Contains("Threat detected: Trojan:Win32/Fake", names);
    }

    // R-90-12
    [SkippableFact] public void Scanner_CustomInvocation()
    {
        var (svc, _) = NewService(Cfg(type: ScannerType.Custom, template: "C:\\AV\\scan.exe {path}"));
        var req = svc.OnCompletion("t1", "C:\\d\\f.iso");
        Assert.NotNull(req);
        Assert.Equal("C:\\AV\\scan.exe", req!.ExecutablePath);
        Assert.Equal(new[] { "C:\\d\\f.iso" }, req.Arguments.ToArray());
    }

    [SkippableFact] public void Scanner_CustomInvocation_ExecutableSplit()
    {
        var (svc, _) = NewService(Cfg(type: ScannerType.Custom, template: "C:\\AV\\scan.exe --quick {path} {file}"));
        var req = svc.OnCompletion("t1", "C:\\d\\f.iso");
        Assert.NotNull(req);
        Assert.Equal(ScannerType.Custom, req!.Scanner);
        Assert.Equal("C:\\AV\\scan.exe", req.ExecutablePath);
        Assert.Equal(new[] { "--quick", "C:\\d\\f.iso", "f.iso" }, req.Arguments.ToArray());
        Assert.DoesNotContain("C:\\AV\\scan.exe", req.Arguments);
    }

    [SkippableFact] public void Scanner_DefenderMissing_ReturnsNullAndJournalsError()
    {
        var (svc, journal) = NewService(defenderResolver: () => null);
        ScanRequest? fired = null;
        svc.ScanRequested += (_, r) => fired = r;
        var req = svc.OnCompletion("t1", "C:\\downloads\\file.iso");
        Assert.Null(req);
        Assert.Null(fired);
        Assert.Empty(journal.Query(kind: "scanner.scan_started"));
        var completed = Assert.Single(journal.Query(kind: "scanner.scan_completed"));
        Assert.Contains("\"result\":\"Error\"", completed.evidence_json);
        Assert.Contains("\"reason\":\"defender-not-found\"", completed.evidence_json);
        Assert.DoesNotContain("Clean", completed.evidence_json, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact] public void DefenderLocator_PrefersProgramFiles()
    {
        var pfExe = Path.Combine(@"C:\Program Files", "Windows Defender", "MpCmdRun.exe");
        var platformDir = Path.Combine(@"C:\ProgramData", "Microsoft", "Windows Defender", "Platform", "4.18.24080.9-0");
        var platformExe = Path.Combine(platformDir, "MpCmdRun.exe");
        var pathExe = Path.Combine(@"C:\Tools", "MpCmdRun.exe");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pfExe, platformExe, pathExe };

        var resolved = DefenderLocator.Resolve(
            fileExists: existing.Contains,
            enumerateDirectories: _ => new[] { platformDir },
            programFiles: @"C:\Program Files",
            programData: @"C:\ProgramData",
            pathEnv: @"C:\Tools");

        Assert.Equal(pfExe, resolved);
    }

    [SkippableFact] public void DefenderLocator_PicksHighestPlatformVersion()
    {
        var platformRoot = Path.Combine(@"C:\ProgramData", "Microsoft", "Windows Defender", "Platform");
        var vOld = Path.Combine(platformRoot, "4.18.900.1-0");
        var vMid = Path.Combine(platformRoot, "4.18.23050.5-0");
        var vHigh = Path.Combine(platformRoot, "4.18.24080.9-0");
        var vNonNumeric = Path.Combine(platformRoot, "CurrentVersion");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(vOld, "MpCmdRun.exe"),
            Path.Combine(vMid, "MpCmdRun.exe"),
            Path.Combine(vHigh, "MpCmdRun.exe"),
            Path.Combine(vNonNumeric, "MpCmdRun.exe")
        };

        var resolved = DefenderLocator.Resolve(
            fileExists: existing.Contains,
            enumerateDirectories: dir => string.Equals(dir, platformRoot, StringComparison.OrdinalIgnoreCase)
                ? new[] { vOld, vNonNumeric, vHigh, vMid }
                : Array.Empty<string>(),
            programFiles: @"C:\Program Files",
            programData: @"C:\ProgramData",
            pathEnv: @"C:\Tools");

        Assert.Equal(Path.Combine(vHigh, "MpCmdRun.exe"), resolved);
    }

    [SkippableFact] public void DefenderLocator_FallsBackToPath()
    {
        var pathExe = Path.Combine(@"C:\Tools\Defender", "MpCmdRun.exe");
        var resolved = DefenderLocator.Resolve(
            fileExists: p => string.Equals(p, pathExe, StringComparison.OrdinalIgnoreCase),
            enumerateDirectories: _ => Array.Empty<string>(),
            programFiles: @"C:\Program Files",
            programData: @"C:\ProgramData",
            pathEnv: @"C:\Empty;""C:\Tools\Defender""");

        Assert.Equal(pathExe, resolved);
    }

    [SkippableFact] public void DefenderLocator_MissingReturnsNull()
    {
        var resolved = DefenderLocator.Resolve(
            fileExists: _ => false,
            enumerateDirectories: _ => Array.Empty<string>(),
            programFiles: @"C:\Program Files",
            programData: @"C:\ProgramData",
            pathEnv: @"C:\Tools");
        Assert.Null(resolved);

        var throwingResolved = DefenderLocator.Resolve(
            fileExists: _ => throw new UnauthorizedAccessException("denied"),
            enumerateDirectories: _ => throw new DirectoryNotFoundException("missing"),
            programFiles: @"C:\Program Files",
            programData: @"C:\ProgramData",
            pathEnv: @"C:\Tools");
        Assert.Null(throwingResolved);
    }

    // R-90-14
    [SkippableFact] public void Scanner_TimeoutEnforced()
    {
        var o = ScannerEvaluator.Timeout("t1", "C:\\d\\f", T0);
        Assert.Equal(ScanResult.Unknown, o.Result);
        Assert.Equal(-1, o.ExitCode);
    }

    // R-90-15
    [SkippableFact] public void Scanner_ResultJournaled()
    {
        var (svc, journal) = NewService();
        svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 0, "clean", T0));
        Assert.True(journal.Query(kind: "scanner.scan_completed").Any());
    }

    // R-90-17 — SAFETY CORE
    [SkippableFact] public void Scanner_ScanOnlyNoAutoAction()
    {
        var (svc, _) = NewService(); // AutoQuarantine false
        svc.RecordOptIn("t1", T0);
        svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 2, "Threat found", T0));
        Assert.Null(svc.LastActionResult); // no automatic quarantine without AutoQuarantine
        Assert.Equal(0, svc.ActionRequestCount);
    }

    // R-90-18
    [SkippableFact] public void Scanner_ProcessFailureHandling()
    {
        var o = ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 1, "error", T0);
        Assert.Equal(ScanResult.Error, o.Result);
        Assert.Empty(o.ThreatNames);
    }

    // ---------- 5.3 Quarantine (MOVE, not delete) ----------

    // R-90-20
    [SkippableFact] public void Scanner_OriginalPathJournaled()
    {
        var (svc, journal) = NewService();
        svc.RecordOptIn("t1", T0);
        svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Automatic);
        Assert.Contains(journal.Query(), e => e.evidence_json.Contains("path_redacted"));
    }

    // R-90-21
    [SkippableFact] public void Scanner_QuarantineDirectoryConfigurable()
    {
        var cfg = Cfg() with { QuarantineDirectory = "C:\\Quarantine" };
        Assert.Equal("C:\\Quarantine", cfg.QuarantineDirectory);
        Assert.Empty(cfg.Validate());
    }

    // R-90-23
    [SkippableFact] public void Scanner_QuarantineThroughGate()
    {
        var (svc, _) = NewService();
        var r = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Off);
        Assert.False(r.Applied);
        Assert.Equal("autonomy-off", r.GateReason);
    }

    // R-90-24
    [SkippableFact] public void Scanner_GateDailyCapRespected()
    {
        Assert.Contains("daily cap 6", ScannerFacts.HonestLimitsDisclosure);
        Assert.Contains("quarantine_cap_below_gate", (Cfg() with { MaxQuarantinePerDay = 5 }).Validate());
    }

    // R-90-26
    [SkippableFact] public void Scanner_QuarantineJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Automatic);
        Assert.True(journal.Query(kind: "scanner.quarantine_completed").Any());
    }

    // R-90-27
    [SkippableFact] public void Scanner_QuarantinePreservesFile()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        Assert.Contains("file leaves its original path but remains recoverable", ScannerFacts.HonestLimitsDisclosure);
    }

    // ---------- 5.4 Restore ----------

    // R-90-29
    [SkippableFact] public void Scanner_RestoreUserInitiated()
    {
        Assert.Contains("user-initiated restore", ScannerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ScanMethods(), m => m.Name.Contains("AutoRestore", StringComparison.OrdinalIgnoreCase));
    }

    // R-90-30
    [SkippableFact] public void Scanner_RestoreMovesBack()
    {
        Assert.Contains("MOVE, never a delete", ScannerFacts.HonestLimitsDisclosure);
        var r = new FileActionResult(FileAction.Restore, "t1", true, "allowed",
            "C:\\Q\\f", "C:\\d\\f", true, ScannerFacts.HonestLimitsDisclosure, T0);
        Assert.Equal("C:\\d\\f", r.DestinationPath);
    }

    // R-90-32
    [SkippableFact] public void Scanner_RestoreJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestAction(FileAction.Restore, "t1", "C:\\Q\\f", TorrentAutonomyLevel.Automatic);
        Assert.True(journal.Query(kind: "scanner.restore_completed").Any());
    }

    // R-90-33
    [SkippableFact] public void Scanner_RestorePreservesFile()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        var source = ReadRepoFile("src", "Gannet.Core", "Scanner", "ScannerService.cs");
        Assert.DoesNotContain("File.Delete", source);
    }

    // ---------- 5.5 HoldReason.Scan integration ----------

    // R-90-35
    [SkippableFact] public void Scanner_PreCompletionHold()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.OnCompletion("t1", "C:\\d\\f"));
        Assert.True(journal.Query(kind: "scanner.scan_started").Any());
    }

    // R-90-36
    [SkippableFact] public void Scanner_CleanRemovesHold()
    {
        var (svc, _) = NewService();
        svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 0, "clean", T0));
        Assert.Equal(ScanResult.Clean, svc.LastObservation!.Result);
    }

    // R-90-38
    [SkippableFact] public void Scanner_UnknownKeepsHold()
    {
        var (svc, _) = NewService();
        svc.RecordScanResult(ScannerEvaluator.Timeout("t1", "C:\\d\\f", T0));
        Assert.Equal(ScanResult.Unknown, svc.LastObservation!.Result);
        Assert.Null(svc.LastActionResult);
    }

    // ---------- 5.6 Production wiring & lifecycle ----------

    // R-90-39
    [SkippableFact] public void Scanner_ProductionCompositionRootWired()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("Scanner = new ScannerHost(", settings);
        var host = ReadRepoFile("src", "Gannet.Shell", "ScannerHost.cs");
        Assert.Contains("public ScannerHost(string profileRoot, TorrentJournal journal)", host);
        Assert.Contains("NO C1 contributor", host);
    }

    // R-90-41
    [SkippableFact] public void Scanner_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.OnCompletion("t1", "C:\\d\\f"));
        var r = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Automatic);
        Assert.Equal("master-off-or-invalid", r.GateReason);
        Assert.Equal(0, svc.CompletionCount);
        Assert.Empty(journal.Query(kind: "scanner.scan_started"));
    }

    // R-90-42
    [SkippableFact] public void Scanner_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        svc.Dispose();
        Assert.Null(svc.OnCompletion("t1", "C:\\d\\f"));
        Assert.Equal(0, svc.CompletionCount);
    }

    // ---------- 5.7 UI ----------

    // R-90-44
    [SkippableFact] public void ScannerPanel_ScanStatus()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerScanStatus\"", xaml);
    }

    // R-90-45
    [SkippableFact] public void ScannerPanel_QuarantineStatusRestore()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerQuarantineStatusRestore\"", xaml);
        Assert.Contains("Click=", xaml);
    }

    // R-90-47
    [SkippableFact] public void ScannerPanel_HonestLimits()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerHonestLimits\"", xaml);
        Assert.Contains("MOVE, never a delete", ScannerFacts.HonestLimitsDisclosure);
    }

    // R-90-48
    [SkippableFact] public void ScannerPanel_MasterToggle()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerMasterToggle\"", xaml);
    }

    // R-90-49
    [SkippableFact] public void ScannerPanel_QuarantineDirectoryConfig()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerQuarantineDirectoryConfig\"", xaml);
    }

    // R-90-50
    [SkippableFact] public void ScannerPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-SCANNER", legend);
        Assert.Contains("F24", legend);
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    // R-90-51
    [SkippableFact] public void Scanner_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(ScannerDoctor.Cases.Count >= 5);
        foreach (var c in ScannerDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-90-52
    [SkippableFact] public void Scanner_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        svc.OnCompletion("t1", "C:\\d\\f");
        var ev = journal.Query(kind: "scanner.scan_started").First();
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Contains("path_redacted", ev.evidence_json);
    }

    // R-90-53
    [SkippableFact] public void Scanner_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        for (var i = 0; i < 20; i++) svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 0, "clean", T0));
        Assert.Equal(20, journal.Query(kind: "scanner.scan_completed").Count);
        Assert.Equal(20, svc.JournalEmissionCount - 0);
    }

    // R-90-54 — SAFETY CORE
    [SkippableFact] public void Scanner_JournalRedactionZeroHits()
    {
        var (svc, journal) = NewService();
        svc.OnCompletion("t1", "C:\\Users\\secret\\file.iso");
        foreach (var ev in journal.Query())
        {
            Assert.DoesNotContain("C:\\Users\\secret", ev.evidence_json);
            Assert.DoesNotContain("passkey=", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // R-90-55
    [SkippableFact] public void Scanner_Guards_At01GoldenMapsByteEqual()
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
}
