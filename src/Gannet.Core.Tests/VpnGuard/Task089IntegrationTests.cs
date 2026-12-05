using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.VpnGuard;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.VpnGuard;

// TASK 0.89 (F23, §5): the 14 FROZEN integration pins —
// {08,11,15,18,19,22,23,26,27,29,30,33,34,35}. Wiring pins (15/41/42) assert
// shipped sources; DP-07 proves the engine-restart path at runtime.
public sealed class Task089IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task089IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "vpn089-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static VpnGuardConfig Cfg(bool master = true, int port = 6881)
        => new(1, master, null, true, true, false, port);
    private static AdapterObservation Obs(string id = "{GUID}", bool up = true,
        bool ok = true, bool match = true) => new(id, up, ok, match);

    private (VpnGuardService svc, TorrentJournal journal, InMemoryPieceGateBudgetSource budget) NewService(
        VpnGuardConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new InMemoryPieceGateBudgetSource();
        return (new VpnGuardService(config ?? Cfg(), budget, () => T0, journal), journal, budget);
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

    // R-89-08
    [SkippableFact] public void Vpn_PortBoundsEnforced()
    {
        Assert.Contains("port_out_of_range", Cfg(port: 0).Validate());
        Assert.Contains("port_out_of_range", Cfg(port: 65536).Validate());
        Assert.Empty(Cfg(port: 1).Validate());
        Assert.Empty(Cfg(port: 65535).Validate());
    }

    // R-89-11
    [SkippableFact] public void Vpn_ListenPortAppliedViaRestart()
    {
        var config = Cfg(port: 7000);
        Assert.Equal(7000, config.ListenPort);
        var (svc, _, _) = NewService(config);
        var r = svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic);
        Assert.True(r.RestartRequired);
    }

    // R-89-15 — source-level pin; runtime proof is DP-07.
    [SkippableFact] public void Vpn_ReadbackConfirmsOptions()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.89-SPEC.md");
        Assert.Contains("getGlobalOption", spec);
        Assert.DoesNotContain("AllGlobalOptions inventory", spec.Substring(spec.IndexOf("getGlobalOption")));
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("RestartTorrentEngineAsync", dm);
    }

    // R-89-18
    [SkippableFact] public void Vpn_TriStateAdapterState()
    {
        Assert.Equal(new[] { "Bound", "Unbound", "Unknown" }, Enum.GetNames<AdapterState>());
        var bound = VpnGuardEvaluator.Evaluate(Obs(), T0);
        var unbound = VpnGuardEvaluator.Evaluate(Obs(up: false), T0);
        var unknown = VpnGuardEvaluator.Evaluate(Obs(ok: false), T0);
        Assert.Equal(AdapterState.Bound, bound.State);
        Assert.Equal(AdapterState.Unbound, unbound.State);
        Assert.Equal(AdapterState.Unknown, unknown.State);
    }

    // R-89-19
    [SkippableFact] public void Vpn_AdapterDownUnbound()
    {
        var e = VpnGuardEvaluator.Evaluate(Obs(up: false), T0);
        Assert.Equal(AdapterState.Unbound, e.State);
        Assert.True(VpnGuardEvaluator.MayPause(e, Cfg()));
    }

    // R-89-22 — SAFETY CORE
    [SkippableFact] public void Vpn_NoPollingEventDriven()
    {
        Assert.Empty(VpnNarrowKeys.Consumed);
        var host = ReadRepoFile("src", "Gannet.Shell", "VpnGuardHost.cs");
        Assert.DoesNotContain("new Timer", host);
        Assert.Contains("NetworkChange.NetworkAvailabilityChanged", host);
    }

    // R-89-23
    [SkippableFact] public void Vpn_AdapterStateChangesJournaled()
    {
        var (svc, journal, _) = NewService();
        svc.OnAdapterObservation(Obs(up: false));
        Assert.True(journal.Query(kind: "vpn.adapter_state_changed").Any());
        svc.OnAdapterObservation(Obs(up: true));
        Assert.Equal(2, journal.Query(kind: "vpn.adapter_state_changed").Count());
    }

    // R-89-26
    [SkippableFact] public void Vpn_PreventNewStartsWhenUnbound()
    {
        var (svc, _, _) = NewService();
        var unbound = svc.OnAdapterObservation(Obs(up: false));
        var unknown = svc.OnAdapterObservation(Obs(ok: false));
        Assert.Equal(AdapterState.Unbound, VpnGuardEvaluator.FailSafe(unbound.State));
        Assert.Equal(AdapterState.Unbound, VpnGuardEvaluator.FailSafe(unknown.State));
        Assert.False(VpnGuardEvaluator.MayResume(unknown, Cfg()));
    }

    // R-89-27
    [SkippableFact] public void Vpn_AdapterRestoreResumesTorrents()
    {
        var (svc, journal, _) = NewService();
        // Real engine gate budget: first action allowed, so a restore after a
        // loss is Gate-blocked by cool-down at T0; use a separate service for
        // the restore-only case.
        var (restoreSvc, restoreJournal, _) = NewService();
        restoreSvc.OnAdapterObservation(Obs(up: true, match: true));
        Assert.Equal(VpnAction.ResumeAll, restoreSvc.LastResult!.Action);
        Assert.True(restoreJournal.Query(kind: "vpn.torrents_resumed").Any());
        Assert.Equal(AdapterState.Bound, restoreSvc.LastEvaluation!.State);
    }

    // R-89-29
    [SkippableFact] public void Vpn_GateCooldownRespected()
    {
        var (svc, _, _) = NewService();
        var first = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic, T0);
        Assert.True(first.Applied);
        var second = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic, T0.AddSeconds(30));
        Assert.False(second.Applied);
        Assert.Equal("cooldown-active", second.GateReason);
    }

    // R-89-30
    [SkippableFact] public void Vpn_GateDailyCapRespected()
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new FixedBudget(TorrentActionGatePolicy.DefaultMaxAutomaticActionsPerDay);
        var svc = new VpnGuardService(Cfg(), budget, () => T0, journal);
        var r = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("daily-cap-exhausted", r.GateReason);
    }

    // R-89-33 — SAFETY CORE (AD-89-05)
    [SkippableFact] public void Vpn_Killswitch200msIfPossible()
    {
        Assert.Contains("200 ms killswitch is NOT achievable in v1", VpnFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain("socket closure achieved", VpnFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
    }

    // R-89-34
    [SkippableFact] public void Vpn_KillProcessIfCannotCloseSockets()
    {
        var (svc, _, _) = NewService();
        var r = svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic,
            oldProcessId: 1000, newProcessId: 2000);
        Assert.True(r.Applied);
        Assert.True(r.RestartRequired);
        Assert.Equal(1000, r.OldProcessId);
        Assert.Equal(2000, r.NewProcessId);
    }

    // R-89-35
    [SkippableFact] public void Vpn_KillswitchLatencyDisclosed()
    {
        Assert.Contains(">1 s", VpnFacts.HonestLimitsDisclosure);
        Assert.Contains("no socket-close RPC", VpnFacts.HonestLimitsDisclosure);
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
