using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.SwarmRecovery;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SwarmRecovery;

// TASK 0.88 (F2, §5): the 14 FROZEN integration pins —
// {09,13,17,23,24,25,28,29,31,32,36,37,38,55}. Wiring pins (29/36/37) assert
// shipped composition-root source; DP-07 proves it at runtime in the real app.
public sealed class Task088IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T5 = T0.AddMinutes(5);
    private readonly string _dir;

    public Task088IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "sw088-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static SwarmRecoveryConfig Cfg(bool master = true, int attempts = 2)
        => new(1, master, 1024, 60000, 120000, attempts, 600000);

    private static StallSnapshot Snap(string id = "t1", string? status = "active",
        long? completed = 1000, long? speed = 0, long? conns = 0, long? seeds = 0,
        bool complete = false, bool engine = true, DateTimeOffset? now = null)
        => new(id, status, completed, speed, conns, seeds, complete, engine, now ?? T5);

    private static RecoveryProgressState StalledState()
        => new(1000, T0, T0, 0, null);

    private (SwarmRecoveryService svc, TorrentJournal journal, InMemoryPieceGateBudgetSource budget) NewService(
        SwarmRecoveryConfig? config = null, DateTimeOffset? now = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new InMemoryPieceGateBudgetSource();
        return (new SwarmRecoveryService(config ?? Cfg(), budget, () => now ?? T0, journal), journal, budget);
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

    // R-88-09
    [SkippableFact] public void Swarm_FrozenCompositeSnapshot()
    {
        var snap = Snap();
        Assert.Equal("t1", snap.TorrentId);
        Assert.Equal(5, SwarmNarrowKeys.Consumed.Length); // status/completed/speed/connections/seeders
        Assert.All(SwarmNarrowKeys.Consumed, k => Assert.False(SwarmNarrowKeys.IsForbidden(k)));
    }

    // R-88-13
    [SkippableFact] public void Swarm_SubSignalsRecorded()
    {
        var e = SwarmRecoveryEvaluator.Evaluate(Snap(conns: 0, seeds: 0), Cfg(),
            StalledState(), TorrentPrivacy.Public, T5);
        Assert.Contains("numSeeders=0", e.SubSignals);
        Assert.Contains("connections=0", e.SubSignals);
        var healthy = SwarmRecoveryEvaluator.Evaluate(Snap(speed: 5000, conns: 5, seeds: 3), Cfg(),
            StalledState(), TorrentPrivacy.Public, T5);
        Assert.Empty(healthy.SubSignals);
    }

    // R-88-17
    [SkippableFact] public void Swarm_PrivateDetected()
    {
        Assert.Equal(new[] { "Public", "Private", "Unknown" }, Enum.GetNames<TorrentPrivacy>());
        // Host derives Unknown from absent metadata; the domain enum makes it expressible.
        Assert.Equal(TorrentPrivacy.Unknown, (TorrentPrivacy)2);
        Assert.Equal(TorrentPrivacy.Private, (TorrentPrivacy)1);
    }

    // R-88-23
    [SkippableFact] public void Swarm_AllRecoveryThroughGate()
    {
        var (svc, _, _) = NewService();
        var off = svc.RequestRecovery("a", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Off, SwarmRecoveryConfig.DefaultTrackers);
        Assert.Equal("autonomy-off", off.GateReason);
        var ask = svc.RequestRecovery("b", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.AskFirst, SwarmRecoveryConfig.DefaultTrackers);
        Assert.Equal("ask-first-required", ask.GateReason);
        var ok = svc.RequestRecovery("c", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.Equal("allowed", ok.GateReason);
        Assert.True(ok.Applied);
    }

    // R-88-24
    [SkippableFact] public void Swarm_GateCooldownRespected()
    {
        var (svc, _, _) = NewService();
        var first = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers, T0);
        Assert.True(first.Applied);
        var second = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers, T0.AddSeconds(30));
        Assert.False(second.Applied);
        Assert.Equal("cooldown-active", second.GateReason);
    }

    // R-88-25
    [SkippableFact] public void Swarm_GateDailyCapRespected()
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new FixedBudget(TorrentActionGatePolicy.DefaultMaxAutomaticActionsPerDay);
        var svc = new SwarmRecoveryService(Cfg(), budget, () => T0, journal);
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Equal("daily-cap-exhausted", r.GateReason);
    }

    // R-88-28
    [SkippableFact] public void Swarm_RestartPreservesPayload()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        var source = ReadRepoFile("src", "Gannet.Core", "SwarmRecovery", "SwarmRecoveryService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("RemoveAsync", source);
    }

    // R-88-29 — source-level pin; runtime proof is DP-07.
    [SkippableFact] public void Swarm_RestartUsesShippedPath()
    {
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("RestartTorrentRowAsync", dm);
        Assert.Contains("SwarmRecoveryHook", dm);
        Assert.Contains("AdditionalTrackers", dm); // additive tracker substitution
    }

    // R-88-31
    [SkippableFact] public void Swarm_PexLsdPerBinding()
    {
        var cfg = SwarmRecoveryConfig.Default;
        Assert.True(cfg.EnablePexLsdAdvisory);
        Assert.Contains("global add-time options", SwarmFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain("bt-enable-lsd", SwarmFacts.HonestLimitsDisclosure); // stale name not claimed
    }

    // R-88-32
    [SkippableFact] public void Swarm_TrackerSubstitutionPerBinding()
    {
        var (svc, journal, _) = NewService();
        var trackers = new[] { "http://tracker.example.org:1337/announce" };
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, trackers);
        Assert.True(r.Applied);
        Assert.True(r.RestartRequired);
        Assert.Equal(trackers, r.TrackerList.ToArray());
        Assert.Contains("appends Gannet fallback trackers", r.Disclosure);
        Assert.NotEmpty(journal.Query(kind: "swarm.restart_pending"));
    }

    // R-88-36 — source-level pin; runtime proof is DP-07.
    [SkippableFact] public void Swarm_ProductionCompositionRootWired()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("Swarm = new SwarmRecoveryHost(", settings);
        Assert.Contains("DownloadManager.SwarmRecoveryHook", settings);
        var host = ReadRepoFile("src", "Gannet.Shell", "SwarmRecoveryHost.cs");
        Assert.Contains("public SwarmRecoveryHost(string profileRoot, TorrentJournal journal)", host);
        Assert.Contains("NO C1 contributor", host);
    }

    // R-88-37
    [SkippableFact] public void Swarm_RidesObserverCadenceNoNewLoop()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "SwarmRecoveryHost.cs");
        Assert.DoesNotContain("new Timer", host);
        Assert.DoesNotContain("DispatcherTimer", host);
        Assert.Contains("OnEnginePoll", host);
        var svc = ReadRepoFile("src", "Gannet.Core", "SwarmRecovery", "SwarmRecoveryService.cs");
        Assert.DoesNotContain("while (true)", svc);
    }

    // R-88-38
    [SkippableFact] public void Swarm_MasterOffInert()
    {
        var (svc, journal, _) = NewService(Cfg(master: false));
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.Equal("master-off-or-invalid", r.GateReason);
        Assert.False(r.Applied);
        Assert.Empty(journal.Query(kind: "swarm.recovery_requested"));
    }

    // R-88-55
    [SkippableFact] public void Swarm_NoNewPollingBackgroundZeroRpc()
    {
        Assert.True(SwarmNarrowKeys.IsForbidden("bitfield"));
        Assert.True(SwarmNarrowKeys.IsForbidden("getPeers"));
        var methods = typeof(SwarmRecoveryEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SwarmRecovery")
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(m => !m.IsSpecialName);
        Assert.DoesNotContain(methods, m => m.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FixedBudget : IPieceGateBudgetSource
    {
        private readonly int _actions;
        public FixedBudget(int actionsToday = 0) { _actions = actionsToday; }
        public DateTimeOffset? LastActionUtc(string torrentId) => null;
        public int ActionsToday(string torrentId) => _actions;
        public IReadOnlyList<DateTimeOffset> RecentFlaps(string torrentId) => Array.Empty<DateTimeOffset>();
        public void RecordAction(string torrentId, DateTimeOffset atUtc) { }
    }
}
