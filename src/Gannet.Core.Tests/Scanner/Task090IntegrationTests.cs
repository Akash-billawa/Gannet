using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.Scanner;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Scanner;

// TASK 0.90 (F24, §5): the 14 FROZEN integration pins —
// {07,10,13,16,19,22,25,28,31,34,37,40,43,46}. Wiring pins (40) assert shipped
// sources; DP-07 proves the real MOVE operation at runtime.
public sealed class Task090IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task090IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "scan090-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static ScannerConfig Cfg(bool master = true, bool auto = false, ScannerType type = ScannerType.Defender,
        string template = "") => new(1, master, true, type, template, "", auto, 300000, 6, 300000);

    private (ScannerService svc, TorrentJournal journal, InMemoryPieceGateBudgetSource budget) NewService(
        ScannerConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new InMemoryPieceGateBudgetSource();
        return (new ScannerService(config ?? Cfg(), budget, () => T0, journal), journal, budget);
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

    // R-90-07
    [SkippableFact] public void ScannerStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        Assert.False(new ScannerStore(path).Load().MasterEnabled);
    }

    // R-90-10
    [SkippableFact] public void Scanner_ExitCodeParsing()
    {
        Assert.Equal(ScanResult.Clean, ScannerEvaluator.MapExitCode(0));
        Assert.Equal(ScanResult.ThreatDetected, ScannerEvaluator.MapExitCode(2));
        Assert.Equal(ScanResult.Error, ScannerEvaluator.MapExitCode(1));
        Assert.Equal(ScanResult.Error, ScannerEvaluator.MapExitCode(-1));
    }

    // R-90-13 — SAFETY CORE
    [SkippableFact] public void Scanner_ArgumentInjectionSafety()
    {
        var good = ScannerEvaluator.ValidateCommand("C:\\AV\\scan.exe {path}");
        Assert.True(good.Valid);
        Assert.Equal(new[] { "C:\\AV\\scan.exe", "{path}" }, good.Tokens.ToArray());
        foreach (var bad in new[] { "scan.exe {path} & calc.exe", "scan.exe {path} | x",
                                    "scan.exe {path} ; y", "scan.exe > out.txt", "scan.exe < in.txt" })
            Assert.False(ScannerEvaluator.ValidateCommand(bad).Valid);
        var args = ScannerEvaluator.Substitute(good, "C:\\d\\f.iso");
        Assert.Equal(new[] { "C:\\AV\\scan.exe", "C:\\d\\f.iso" }, args.ToArray());
    }

    // R-90-16
    [SkippableFact] public void Scanner_NoRealTimeHook()
    {
        Assert.Contains("no real-time engine hook", ScannerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ScanMethods(), m => m.Name.Contains("Hook", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Monitor", StringComparison.OrdinalIgnoreCase));
    }

    // R-90-19 — SAFETY CORE
    [SkippableFact] public void Scanner_QuarantineIsMoveNotDelete()
    {
        Assert.Contains("MOVE, never a delete", ScannerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(ScanMethods(), m => m.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase));
        var source = ReadRepoFile("src", "Gannet.Core", "Scanner", "ScannerService.cs");
        Assert.DoesNotContain("File.Delete", source);
    }

    // R-90-22 — SAFETY CORE
    [SkippableFact] public void Scanner_QuarantineRequiresApproval()
    {
        var (svc, _, _) = NewService(Cfg(auto: true)); // even with AutoQuarantine, opt-in is required
        svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 2, "Threat found", T0));
        Assert.Null(svc.LastActionResult); // no opt-in recorded
        Assert.Equal(0, svc.ActionRequestCount);
        svc.RecordOptIn("t2", T0);
        Assert.True(svc.IsApproved("t2"));
        svc.RecordScanResult(ScannerEvaluator.FromProcess("t2", "C:\\d\\f2", 2, "Threat found", T0));
        Assert.NotNull(svc.LastActionResult);
        Assert.Equal(FileAction.Quarantine, svc.LastActionResult!.Action);
        Assert.True(svc.LastActionResult.RecordedOptIn);
    }

    // R-90-25
    [SkippableFact] public void Scanner_GateCooldownRespected()
    {
        var (svc, _, _) = NewService();
        var first = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Automatic, T0);
        Assert.True(first.Applied);
        var second = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Automatic, T0.AddSeconds(30));
        Assert.False(second.Applied);
        Assert.Equal("cooldown-active", second.GateReason);
    }

    // R-90-28
    [SkippableFact] public void Scanner_QuarantineFailureNoDelete()
    {
        var source = ReadRepoFile("src", "Gannet.Core", "Scanner", "ScannerService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("Directory.Delete", source);
        var host = ReadRepoFile("src", "Gannet.Shell", "ScannerHost.cs");
        Assert.DoesNotContain("File.Delete", host);
    }

    // R-90-31
    [SkippableFact] public void Scanner_RestoreThroughGate()
    {
        var (svc, _, _) = NewService();
        var r = svc.RequestAction(FileAction.Restore, "t1", "C:\\Q\\f", TorrentAutonomyLevel.AskFirst);
        Assert.False(r.Applied);
        Assert.Equal("ask-first-required", r.GateReason);
    }

    // R-90-34
    [SkippableFact] public void Scanner_HoldReasonScanExists()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Equal(9, (int)TorrentHoldReason.Scan);
        var spec = ReadRepoFile("docs", "specs", "TASK-0.90-SPEC.md");
        Assert.Contains("HoldReason.Scan", spec);
    }

    // R-90-37
    [SkippableFact] public void Scanner_ThreatKeepsHold()
    {
        var (svc, _, _) = NewService();
        var o = svc.RecordScanResult(ScannerEvaluator.FromProcess("t1", "C:\\d\\f", 2, "Threat found", T0));
        Assert.Equal(ScanResult.ThreatDetected, o.Result);
        Assert.Null(svc.LastActionResult); // hold retained, no auto action
    }

    // R-90-40
    [SkippableFact] public void Scanner_SubscribesToCompletionEvent()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "ScannerHost.cs");
        Assert.Contains("RowFinished", host);
        Assert.Contains("-=", host); // unsubscribe on dispose
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("RowFinished?.Invoke", dm);
    }

    // R-90-43
    [SkippableFact] public void Scanner_NoBypassGateOperations()
    {
        Assert.DoesNotContain(ScanMethods(), m => m.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Move", StringComparison.OrdinalIgnoreCase));
        var (svc, _, _) = NewService();
        var r = svc.RequestAction(FileAction.Quarantine, "t1", "C:\\d\\f", TorrentAutonomyLevel.Off);
        Assert.False(r.Applied);
        Assert.Equal("autonomy-off", r.GateReason);
    }

    // R-90-46
    [SkippableFact] public void ScannerPanel_CustomScannerConfig()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "ScannerPanel.xaml");
        Assert.Contains("AutomationId=\"ScannerCustomScannerConfig\"", xaml);
    }

    private sealed class FixedBudget : IPieceGateBudgetSource
    {
        private readonly int _actions;
        public FixedBudget(int actionsToday) { _actions = actionsToday; }
        public DateTimeOffset? LastActionUtc(string torrentId) => null;
        public int ActionsToday(string torrentId) => _actions;
        public IReadOnlyList<DateTimeOffset> RecentFlaps(string torrentId) => Array.Empty<DateTimeOffset>();
        public void RecordAction(string torrentId, DateTimeOffset atUtc) { }
    }
}
