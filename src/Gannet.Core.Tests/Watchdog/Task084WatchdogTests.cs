using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Watchdog;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Watchdog;

// TASK 0.84 (F25, §5): the 40 non-integration pins (R-84-01..08, 16..18, 21,
// 25..34, 47..64). The 24 integration pins live in Task084IntegrationTests.cs.
public sealed class Task084WatchdogTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task084WatchdogTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "wd084-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private string NewStorePath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");

    private static WatchdogConfig Cfg(
        int version = 1, bool master = true, int budget = 400,
        double engage = 1.00, double release = 0.85, double emergency = 1.50,
        int engageDwell = 10000, int releaseDwell = 60000, int emergencyDwell = 5000,
        int brakeJ = 2, int emergencyJ = 1,
        long memoryBudget = 0, long memoryBrakeBytes = 0, long memoryEmergencyBytes = 0,
        int staleHold = 60000, int expiry = 15000)
        => new(version, master, budget, engage, release, emergency, engageDwell, releaseDwell,
            emergencyDwell, brakeJ, emergencyJ, memoryBudget, memoryBrakeBytes,
            memoryEmergencyBytes, staleHold, expiry);

    private static ResourceSnapshot Snap(
        long? connections = 100, long? active = 2, long? leechers = 2,
        TriBool engine = TriBool.True, long? workingSet = null,
        DateTimeOffset? built = null, TimeSpan? maxAge = null,
        IReadOnlyList<PeerMaxPeersRead>? peers = null,
        DateTimeOffset? connectionsAsOf = null, DateTimeOffset? workingSetAsOf = null)
    {
        var b = built ?? T0;
        return ResourceSnapshotBuilder.Build(b, maxAge ?? ResourceSnapshotBuilder.DefaultMaxFactAge,
            connections, active, leechers, engine, workingSet,
            coreAsOf: b, connectionsAsOf: connectionsAsOf ?? b, workingSetAsOf: workingSetAsOf ?? b,
            peerReads: peers);
    }

    private static WatchdogResult Eval(ResourceSnapshot s, WatchdogConfig c,
        WatchdogDwellState? state = null, DateTimeOffset? now = null)
        => BrakeEvaluator.Evaluate(s, c, state ?? WatchdogDwellState.Initial, now ?? T0);

    private static PeerMaxPeersRead Unset(string id = "t") => new(id, PeerMaxPeersState.UnsetDefaultDerived);
    private static PeerMaxPeersRead ReadFail(string id = "t") => new(id, PeerMaxPeersState.ReadFailure);

    private sealed class FakeSource : IResourceSnapshotSource
    {
        public event EventHandler<ResourceSnapshot>? SnapshotPublished;
        public void Raise(ResourceSnapshot s) => SnapshotPublished?.Invoke(this, s);
    }

    private static bool IsInitOnlySetter(PropertyInfo p)
    {
        var setter = p.SetMethod;
        if (setter is null) return true;
        return setter.ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
    }

    private static string FindRepoRoot()
    {
        var candidates = new List<string>();
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) candidates.Add(d.FullName);
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent) candidates.Add(d.FullName);
        foreach (var c in candidates)
        {
            var p = Path.Combine(c, "Gannet.sln");
            if (File.Exists(p)) return c;
        }
        throw new DirectoryNotFoundException("Repo root containing Gannet.sln was not found.");
    }

    private static string GoldenFor(TorrentSettings settings, bool isPrivate)
    {
        var result = TorrentOptionBuilder.Build(settings, isPrivate);
        return string.Join("\n", result.Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
    }

    // ---------- 5.1 Configuration & store ----------

    [SkippableFact] public void Watchdog_Config_RoundTripsAllFields()
    {
        var cfg = Cfg(version: 1, master: true, budget: 321, engage: 1.10, release: 0.75,
            emergency: 1.75, engageDwell: 1111, releaseDwell: 2222, emergencyDwell: 333,
            brakeJ: 4, emergencyJ: 2, memoryBudget: 4096, memoryBrakeBytes: 512,
            memoryEmergencyBytes: 256, staleHold: 4444, expiry: 5555);
        var path = NewStorePath();
        var store = new WatchdogStore(path);
        Assert.True(store.TrySave(cfg));

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var r = json.RootElement;
        Assert.Equal(1, r.GetProperty("Version").GetInt32());
        Assert.True(r.GetProperty("MasterEnabled").GetBoolean());
        Assert.Equal(321, r.GetProperty("ConnectionBudget").GetInt32());
        Assert.Equal(1.10, r.GetProperty("EngageFactor").GetDouble());
        Assert.Equal(0.75, r.GetProperty("ReleaseFactor").GetDouble());
        Assert.Equal(1.75, r.GetProperty("EmergencyFactor").GetDouble());
        Assert.Equal(1111, r.GetProperty("EngageDwellMs").GetInt32());
        Assert.Equal(2222, r.GetProperty("ReleaseDwellMs").GetInt32());
        Assert.Equal(333, r.GetProperty("EmergencyDwellMs").GetInt32());
        Assert.Equal(4, r.GetProperty("BrakeMaxConcurrent").GetInt32());
        Assert.Equal(2, r.GetProperty("EmergencyMaxConcurrent").GetInt32());
        Assert.Equal(4096, r.GetProperty("MemoryBudgetBytes").GetInt64());
        Assert.Equal(512, r.GetProperty("MemoryBrakeDownloadBytes").GetInt64());
        Assert.Equal(256, r.GetProperty("MemoryEmergencyDownloadBytes").GetInt64());
        Assert.Equal(4444, r.GetProperty("StaleHoldMs").GetInt32());
        Assert.Equal(5555, r.GetProperty("ContributionExpiryMs").GetInt32());

        var loaded = store.Load();
        Assert.Equal(cfg, loaded);
    }

    [SkippableFact] public void WatchdogStore_AtomicWriteVersioned()
    {
        var path = NewStorePath();
        var store = new WatchdogStore(path);
        Assert.True(store.TrySave(Cfg(version: 0, budget: 401)));
        using (var first = JsonDocument.Parse(File.ReadAllText(path)))
            Assert.Equal(1, first.RootElement.GetProperty("Version").GetInt32()); // monotonic floor
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        Assert.True(store.TrySave(Cfg(version: 1, budget: 402)));
        using (var second = JsonDocument.Parse(File.ReadAllText(path)))
            Assert.Equal(402, second.RootElement.GetProperty("ConnectionBudget").GetInt32());
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        Assert.True(store.TrySave(Cfg(version: 1, budget: 405)));
        Assert.Equal(1, store.Load().Version);
        Assert.Equal(405, store.Load().ConnectionBudget);
    }

    [SkippableFact] public void WatchdogStore_CorruptRejectedNoThrow()
    {
        var path = NewStorePath();
        File.WriteAllText(path, "{ this is deliberately not valid json ");
        var journalPath = Path.Combine(_dir, "corrupt.db");
        using var journal = new TorrentJournal(journalPath);
        var store = new WatchdogStore(path, journal);
        var loaded = store.Load();
        Assert.False(loaded.MasterEnabled); // inert
        var events = journal.Query(kind: "watchdog.invalid_store");
        Assert.NotEmpty(events);
        Assert.Contains("load_inert", events[0].evidence_json);
    }

    [SkippableFact] public void WatchdogStore_MissingAppliesDefaults()
    {
        var path = Path.Combine(_dir, "does-not-exist.json");
        Assert.False(File.Exists(path));
        var loaded = new WatchdogStore(path).Load();
        Assert.Equal(WatchdogConfig.Default, loaded);
        Assert.True(loaded.MasterEnabled);
        Assert.Equal(400, loaded.ConnectionBudget);
        Assert.False(loaded.MemoryBudgetBytes > 0); // memory ladder ships disabled (D-84-01)

        var result = Eval(Snap(), loaded);
        Assert.Equal(BrakeLevel.Normal, result.Level);
        Assert.Empty(result.Contributions);
    }

    [SkippableFact] public void Watchdog_Config_BoundsEnforced()
    {
        var store = new WatchdogStore(NewStorePath());
        Assert.Empty(store.Validate(Cfg()));
        Assert.Contains(store.Validate(Cfg(budget: 0)), e => e == "budget<1");
        Assert.Contains(store.Validate(Cfg(brakeJ: 0)), e => e == "brake_j<1");
        Assert.Contains(store.Validate(Cfg(emergencyJ: 0)), e => e == "emergency_j<1");
        Assert.Contains(store.Validate(Cfg(engageDwell: -1)), e => e == "engage_dwell<0");
        Assert.Contains(store.Validate(Cfg(releaseDwell: -1)), e => e == "release_dwell<0");
        Assert.Contains(store.Validate(Cfg(emergencyDwell: -1)), e => e == "emergency_dwell<0");
        Assert.Contains(store.Validate(Cfg(staleHold: -1)), e => e == "stale_hold<0");
        Assert.Contains(store.Validate(Cfg(expiry: -1)), e => e == "expiry<0");
        Assert.False(store.TrySave(Cfg(budget: 0)));
    }

    [SkippableFact] public void Watchdog_Config_FactorOrderStrict()
    {
        var store = new WatchdogStore(NewStorePath());
        Assert.Empty(store.Validate(Cfg(release: 0.85, engage: 1.00, emergency: 1.50)));
        Assert.Contains(store.Validate(Cfg(release: 1.00, engage: 1.00, emergency: 1.50)),
            e => e == "factor_order_not_strict");
        Assert.Contains(store.Validate(Cfg(release: 0.85, engage: 1.50, emergency: 1.50)),
            e => e == "factor_order_not_strict");
        Assert.Contains(store.Validate(Cfg(release: 1.10, engage: 1.00, emergency: 1.50)),
            e => e == "factor_order_not_strict");
        Assert.Contains(store.Validate(Cfg(release: 0.0, engage: 1.00, emergency: 1.50)),
            e => e == "factor_order_not_strict");
    }

    [SkippableFact] public void Watchdog_InvalidConfigInertNotClamped()
    {
        var bad = Cfg(budget: 0, brakeJ: 0);
        var result = Eval(Snap(connections: 900), bad);
        Assert.Equal(BrakeLevel.Normal, result.Level);
        Assert.Empty(result.Contributions);
        Assert.Equal(WatchdogStatus.NotProtecting, result.Status);
        Assert.Equal("invalid_config", result.Reason);
        // Never a silent clamp: the caller's document is untouched.
        Assert.Equal(0, bad.ConnectionBudget);
        Assert.Equal(0, bad.BrakeMaxConcurrent);
        Assert.False(new WatchdogStore(NewStorePath()).TrySave(bad));
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "invalid_config_store");
    }

    [SkippableFact] public void WatchdogStore_NewerVersionInert()
    {
        var path = NewStorePath();
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg(version: WatchdogStore.CurrentVersion + 1)));
        var journalPath = Path.Combine(_dir, "newer.db");
        using var journal = new TorrentJournal(journalPath);
        var loaded = new WatchdogStore(path, journal).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Contains("newer_version", journal.Query(kind: "watchdog.invalid_store")[0].evidence_json);
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "newer_store_version" && c.AutonomyDefault == "AskFirst");
    }

    // ---------- 5.2 Snapshot & signal health (unit subset) ----------

    [SkippableFact] public void Watchdog_PerSignalHealthReported()
    {
        var s = Snap(connections: 420,
            connectionsAsOf: T0.AddSeconds(-61), workingSet: null); // stale connections, unknown working set
        Assert.Equal(SignalHealth.Stale, s.AggregateConnections.Health);
        Assert.Equal(SignalHealth.Available, s.ActiveCount.Health);
        Assert.Equal(SignalHealth.Unknown, s.WorkingSetBytes.Health);
        Assert.Equal(TriBool.Unknown, s.WorkingSetKnown);
        Assert.Equal(T0.AddSeconds(-61), s.AggregateConnections.AsOfUtc);
        Assert.False(s.AggregateConnections.CanExertPressure); // stale => no pressure
    }

    [SkippableFact] public void Watchdog_NoHealthyWithMissingCoverage()
    {
        // (a) Required signal Unknown => status != Healthy, no pressure from it.
        var missing = Eval(Snap(connections: null), Cfg());
        Assert.NotEqual(WatchdogStatus.Healthy, missing.Status);
        Assert.Equal(WatchdogStatus.NotProtecting, missing.Status); // only required signal is missing
        Assert.Equal(BrakeLevel.Normal, missing.Level);
        Assert.Empty(missing.Contributions);

        // (b) D-84-02: memory ladder disabled => workingSetBytes is NOT required;
        // Healthy is correct, but the status carries its coverage scope.
        var disabledMemory = Eval(Snap(connections: 100, workingSet: null), Cfg());
        Assert.Equal(WatchdogStatus.Healthy, disabledMemory.Status);
        Assert.True(disabledMemory.CoverageScope.Covers("connection"));
        Assert.False(disabledMemory.CoverageScope.Covers("memory"));
        Assert.False(disabledMemory.CoverageScope.Requires("workingSetBytes"));

        // (c) Memory ladder enabled + working set Unknown => Degraded, never Healthy.
        var degraded = Eval(Snap(connections: 100, workingSet: null),
            Cfg(memoryBudget: 1024, memoryBrakeBytes: 512));
        Assert.Equal(WatchdogStatus.Degraded, degraded.Status);
        Assert.NotEqual(WatchdogStatus.Healthy, degraded.Status);
    }

    [SkippableFact] public void Watchdog_SnapshotImmutable()
    {
        var snap = Snap(connections: 450, peers: new[] { Unset("a"), Unset("b") });
        var before = JsonSerializer.Serialize(snap);
        Eval(snap, Cfg());
        Eval(snap, Cfg(), WatchdogDwellState.Initial, T0.AddSeconds(20));
        Assert.Equal(before, JsonSerializer.Serialize(snap));
        Assert.All(typeof(SignalSample).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
    }

    // ---------- 5.3 Budget model (unit subset) ----------

    [SkippableFact] public void Watchdog_NominalSumIsNotCeiling()
    {
        var peers = Enumerable.Range(0, 10).Select(i => Unset("t" + i)).ToArray(); // 10 x 55 = 550 > 400
        var snap = Snap(connections: 100, peers: peers);
        Assert.Equal(550, snap.EffectivePeersSum.Value);
        var result = Eval(snap, Cfg());
        Assert.True(result.OverSubscriptionAdvisory);
        Assert.Equal(BrakeLevel.Normal, result.Level); // advisory only, no brake
        Assert.Empty(result.Contributions);
        Assert.Contains("not a ceiling", WatchdogBudgetFacts.OvershootDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unbounded", WatchdogBudgetFacts.OvershootDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(55, WatchdogBudgetFacts.DefaultBtMaxPeers);
    }

    // ---------- 5.4 Ladder, hysteresis, dwell ----------

    [SkippableFact] public void Watchdog_LevelsExact()
    {
        Assert.Equal(new[] { "Normal", "Brake", "Emergency" }, Enum.GetNames<BrakeLevel>());
        Assert.Equal(0, (int)BrakeLevel.Normal);
        Assert.Equal(1, (int)BrakeLevel.Brake);
        Assert.Equal(2, (int)BrakeLevel.Emergency);
    }

    [SkippableFact] public void Watchdog_EngageBrakeDwell()
    {
        var cfg = Cfg(engageDwell: 10000);
        var snap = Snap(connections: 450);
        var r1 = Eval(snap, cfg, WatchdogDwellState.Initial, T0);
        Assert.Equal(BrakeLevel.Normal, r1.Level);
        var r2 = Eval(snap, cfg, r1.NextState, T0.AddMilliseconds(9999));
        Assert.Equal(BrakeLevel.Normal, r2.Level);
        var r3 = Eval(snap, cfg, r2.NextState, T0.AddMilliseconds(10000));
        Assert.Equal(BrakeLevel.Brake, r3.Level);
        Assert.Equal(2, r3.Contributions[BrakeEvaluator.OptionConcurrent]);
    }

    [SkippableFact] public void Watchdog_EngageEmergencyDwell()
    {
        var cfg = Cfg(emergencyDwell: 5000);
        var snap = Snap(connections: 700);
        var r1 = Eval(snap, cfg, WatchdogDwellState.Initial, T0);
        Assert.Equal(BrakeLevel.Normal, r1.Level);
        var r2 = Eval(snap, cfg, r1.NextState, T0.AddMilliseconds(4999));
        Assert.Equal(BrakeLevel.Normal, r2.Level);
        var r3 = Eval(snap, cfg, r2.NextState, T0.AddMilliseconds(5000));
        Assert.Equal(BrakeLevel.Emergency, r3.Level);
        Assert.Equal(1, r3.Contributions[BrakeEvaluator.OptionConcurrent]);
    }

    [SkippableFact] public void Watchdog_ReleaseDwell()
    {
        var cfg = Cfg(releaseDwell: 60000);
        // Long dwell advance: keep the snapshot fresh so this pin isolates release dwell.
        var snap = Snap(connections: 100, maxAge: TimeSpan.FromHours(1));
        var brake = new WatchdogDwellState(Level: BrakeLevel.Brake, ConnectionLevel: BrakeLevel.Brake,
            ConnReleaseSince: T0);
        var early = Eval(snap, cfg, brake, T0.AddMilliseconds(59999));
        Assert.Equal(BrakeLevel.Brake, early.Level);
        var due = Eval(snap, cfg, brake, T0.AddMilliseconds(60000));
        Assert.Equal(BrakeLevel.Normal, due.Level);
        Assert.Empty(due.Contributions);
    }

    [SkippableFact] public void Watchdog_StepwiseReleaseOnly()
    {
        var cfg = Cfg(releaseDwell: 1000);
        var snap = Snap(connections: 100);
        var emergency = new WatchdogDwellState(Level: BrakeLevel.Emergency,
            ConnectionLevel: BrakeLevel.Emergency, ConnReleaseSince: T0);
        var first = Eval(snap, cfg, emergency, T0.AddMilliseconds(2000));
        Assert.Equal(BrakeLevel.Brake, first.Level); // Emergency -> Brake, never straight to Normal
        // AD-84-02 ¶3 (persist-dwell): feed the ACTUAL next state one tick later.
        // Release is asserted to proceed one level per evaluation once the dwell
        // is satisfied — no re-wait at the second step. A future flip to
        // reset-per-step would fail here instead of passing silently.
        var chained = Eval(snap, cfg, first.NextState, T0.AddMilliseconds(3000));
        Assert.Equal(BrakeLevel.Normal, chained.Level); // 1 tick after Emergency->Brake
        var brake = new WatchdogDwellState(Level: BrakeLevel.Brake, ConnectionLevel: BrakeLevel.Brake,
            ConnReleaseSince: T0);
        var second = Eval(snap, cfg, brake, T0.AddMilliseconds(2000));
        Assert.Equal(BrakeLevel.Normal, second.Level);
    }

    [SkippableFact] public void Watchdog_HysteresisNoBoundaryFlap()
    {
        var cfg = Cfg(engage: 1.00, release: 0.85, engageDwell: 100, releaseDwell: 100);
        // Engage Brake first.
        var r = Eval(Snap(connections: 450), cfg, WatchdogDwellState.Initial, T0);
        r = Eval(Snap(connections: 450), cfg, r.NextState, T0.AddMilliseconds(100));
        Assert.Equal(BrakeLevel.Brake, r.Level);

        // Deadband 340 < connections < 400: hold Brake, never flap to Normal and back.
        var held = r;
        for (var i = 1; i <= 50; i++)
            held = Eval(Snap(connections: i % 2 == 0 ? 399 : 350), cfg, held.NextState,
                T0.AddMilliseconds(100 + i * 100));
        Assert.Equal(BrakeLevel.Brake, held.Level);

        // Only below the release factor, sustained, does it release.
        var low = Eval(Snap(connections: 339), cfg, held.NextState, T0.AddMilliseconds(6000));
        Assert.Equal(BrakeLevel.Brake, low.Level); // release dwell not yet met
        var released = Eval(Snap(connections: 339), cfg, low.NextState, T0.AddMilliseconds(6100));
        Assert.Equal(BrakeLevel.Normal, released.Level);
    }

    [SkippableFact] public void Watchdog_DwellStateInjectedDeterministic()
    {
        var cfg = Cfg(engageDwell: 1000);
        var snap = Snap(connections: 450);
        var a = Eval(snap, cfg, WatchdogDwellState.Initial, T0.AddMilliseconds(500));
        var b = Eval(snap, cfg, WatchdogDwellState.Initial, T0.AddMilliseconds(500));
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));
        Assert.Equal(a.NextState, b.NextState);

        // A different injected counter changes the answer at the same 'now' — proving
        // the counter is genuinely injected state, not a hidden clock.
        var primed = new WatchdogDwellState(ConnBrakeSince: T0.AddMilliseconds(-600));
        var c = Eval(snap, cfg, primed, T0.AddMilliseconds(500));
        Assert.Equal(BrakeLevel.Brake, c.Level);
    }

    [SkippableFact] public void Watchdog_JitterTransitionsBounded()
    {
        // S1: 500 evaluations oscillating around the engage threshold. Independent
        // expected bound: 2 transitions (dwell resets in the deadband, so 0 occurs).
        var cfg = Cfg(engageDwell: 10000, releaseDwell: 10000);
        var state = WatchdogDwellState.Initial;
        var transitions = 0;
        var journalEvents = 0;
        var last = BrakeLevel.Normal;
        for (var i = 0; i < 500; i++)
        {
            var connections = i % 2 == 0 ? 420 : 360; // above engage / in deadband
            var r = Eval(Snap(connections: connections), cfg, state,
                T0.AddMilliseconds(i * 1500));
            if (r.Level != last) { transitions++; last = r.Level; }
            if (r.JournalEventKind is not null) journalEvents++;
            state = r.NextState;
        }
        Assert.Equal(0, transitions); // observed; bounded by the independent expected bound 2
        Assert.True(transitions <= 2);
        Assert.Equal(0, journalEvents); // no per-evaluation flood
    }

    [SkippableFact] public void Watchdog_TransitionsJournaledWithReasons()
    {
        var cfg = Cfg(engageDwell: 0);
        var r = Eval(Snap(connections: 450), cfg, WatchdogDwellState.Initial, T0);
        Assert.Equal(BrakeLevel.Brake, r.Level);
        Assert.Equal("watchdog.level_changed", r.JournalEventKind);
        Assert.Contains("observed=450", r.Reason, StringComparison.Ordinal);
        Assert.Contains("budget=400", r.Reason, StringComparison.Ordinal);
        Assert.NotNull(r.JournalEventKind);
        Assert.True(WatchdogJournalKinds.IsWatchdogKind(r.JournalEventKind!));
    }

    [SkippableFact] public void Watchdog_MemoryLadderAnalogous()
    {
        // Logic-only pin: in production the memory ladder is unreachable because
        // B7 found no working-set provider and MemoryBudgetBytes defaults to 0 (D-84-02).
        var cfg = Cfg(memoryBudget: 1000, memoryBrakeBytes: 512, memoryEmergencyBytes: 256,
            engageDwell: 0, emergencyDwell: 0);
        var brake = Eval(Snap(connections: 100, workingSet: 1100), cfg);
        Assert.Equal(BrakeLevel.Brake, brake.MemoryLevel);
        Assert.Equal(BrakeLevel.Normal, brake.ConnectionLevel);
        Assert.Equal(512, brake.Contributions[BrakeEvaluator.OptionDownload]);
        Assert.False(brake.HasContribution(BrakeEvaluator.OptionConcurrent));

        var emergency = Eval(Snap(connections: 100, workingSet: 1600), cfg);
        Assert.Equal(BrakeLevel.Emergency, emergency.MemoryLevel);
        Assert.Equal(256, emergency.Contributions[BrakeEvaluator.OptionDownload]);
    }

    // ---------- 5.6 Lifecycle (unit subset) ----------

    [SkippableFact] public void Watchdog_DisposeUnsubscribes()
    {
        var source = new FakeSource();
        var contributor = new WatchdogContributor();
        var service = new WatchdogService(source, contributor, Cfg());
        Assert.True(service.IsSubscribed);
        source.Raise(Snap(connections: 100));
        Assert.Equal(1, service.EvaluationCount);
        service.Dispose();
        Assert.False(service.IsSubscribed);
        source.Raise(Snap(connections: 450));
        Assert.Equal(1, service.EvaluationCount); // no evaluation after unsubscribe
    }

    [SkippableFact] public void Watchdog_NoDirectEngineOrGateCalls()
    {
        var t = typeof(WatchdogContributor);
        Assert.Equal(new[] { typeof(ICapContributorProvider) }, t.GetInterfaces());
        var watchdogTypes = typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(x => x.Namespace == "Gannet.Core.Watchdog").ToArray();
        Assert.NotEmpty(watchdogTypes);
        foreach (var type in watchdogTypes)
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(Regex.IsMatch(m.Name,
                    @"\b(Gate|Rpc|Aria2|Apply|Send|Call|Invoke|Request|Delete)\b", RegexOptions.IgnoreCase),
                    m.Name);
            }
        }
        Assert.Equal("watchdog.f25", WatchdogContributor.SourceIdValue);
    }

    // ---------- 5.7 UI view-model pins (data contract from Core) ----------

    [SkippableFact] public void WatchdogPanel_StatusBadgeNeverHealthyOnUnknown()
    {
        var unknown = Eval(Snap(connections: null), Cfg());
        Assert.NotEqual(WatchdogStatus.Healthy, unknown.Status);
        Assert.Equal(WatchdogStatus.NotProtecting, unknown.Status);
        // A healthy badge is only emitted when coverage is complete.
        var healthy = Eval(Snap(connections: 100), Cfg());
        Assert.Equal(WatchdogStatus.Healthy, healthy.Status);
        Assert.Contains(Enum.GetNames<WatchdogStatus>(), s => s == healthy.Status.ToString());
    }

    [SkippableFact] public void WatchdogPanel_LevelAndContribution()
    {
        var r = Eval(Snap(connections: 450), Cfg(engageDwell: 0));
        Assert.Equal(BrakeLevel.Brake, r.Level);
        var contribution = Assert.Single(r.Contributions);
        Assert.Equal(BrakeEvaluator.OptionConcurrent, contribution.Key);
        Assert.Equal(2, contribution.Value);
    }

    [SkippableFact] public void WatchdogPanel_SignalTableAvailability()
    {
        var s = Snap(connections: 420, active: 3, leechers: 2, workingSet: 2048,
            connectionsAsOf: T0.AddSeconds(-1), workingSetAsOf: T0.AddSeconds(-2));
        var r = Eval(s, Cfg(memoryBudget: 4096));
        Assert.Equal(SignalHealth.Available, s.AggregateConnections.Health);
        Assert.Equal(SignalHealth.Available, s.ActiveLeecherCount.Health); // explicitly supplied
        Assert.Equal(T0.AddSeconds(-2), s.WorkingSetBytes.AsOfUtc);
        Assert.Equal(SignalHealth.Available, s.WorkingSetBytes.Health);
        Assert.Empty(r.UnknownSignals); // all REQUIRED signals available
    }

    [SkippableFact] public void WatchdogPanel_OverSubscriptionAdvisory()
    {
        var peers = Enumerable.Range(0, 10).Select(i => Unset("t" + i)).ToArray();
        var r = Eval(Snap(connections: 100, peers: peers), Cfg());
        Assert.True(r.OverSubscriptionAdvisory);
        Assert.Equal(BrakeLevel.Normal, r.Level);
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "peer_budget_over_subscribed"
            && c.AutonomyDefault == "AdviseOnly");
    }

    [SkippableFact] public void WatchdogPanel_EffectiveClickThroughToC1()
    {
        var c = new WatchdogContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long> { [BrakeEvaluator.OptionConcurrent] = 2 },
            T0, 15000));
        var contribution = c.GetCurrentContribution();
        Assert.NotNull(contribution);
        Assert.Equal("watchdog.f25", contribution!.SourceId);
        Assert.Equal(ContributorPriorityClass.SOFT, contribution.PriorityClass);
    }

    [SkippableFact] public void WatchdogPanel_HonestLimitsAndSettingsValidation()
    {
        Assert.Equal(21000, WatchdogTiming.EndToEndLatencyBoundMs);
        Assert.Equal(WatchdogTiming.ObserverPollMaxMs + WatchdogTiming.EngageDwellMaxMs
            + WatchdogTiming.C1DebounceMaxMs + WatchdogTiming.DriverMaxMs + WatchdogTiming.ApplyMaxMs,
            WatchdogTiming.EndToEndLatencyBoundMs);
        Assert.Contains("~21s", WatchdogTiming.EndToEndLatencyBoundDescription);
        Assert.Contains("Reactive only", WatchdogBudgetFacts.OvershootDisclosure);
        var store = new WatchdogStore(NewStorePath());
        Assert.Contains(store.Validate(Cfg(budget: 0)), e => e == "budget<1");
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    [SkippableFact] public void Watchdog_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.Equal(8, WatchdogDoctor.Cases.Count);
        foreach (var c in WatchdogDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Test), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.AutonomyDefault), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Summary), c.Id);
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        foreach (var id in new[] { "required_signal_unavailable", "snapshots_stale",
            "peer_budget_over_subscribed", "invalid_config_store", "disabled_while_expected",
            "resolver_inert", "brake_held_no_pressure", "newer_store_version" })
            Assert.Contains(WatchdogDoctor.Cases, c => c.Id == id);
    }

    [SkippableFact] public void Watchdog_JournalEventsRequiredFields()
    {
        var result = Eval(Snap(connections: 450), Cfg(engageDwell: 0));
        var ev = WatchdogJournal.Create("watchdog.level_changed", result, Cfg(),
            signal: "aggregateConnections", option: BrakeEvaluator.OptionConcurrent,
            oldValue: 0, newValue: 2, reason: "connection_brake");
        Assert.NotEmpty(ev.event_id);
        Assert.NotEmpty(ev.ts_utc);
        foreach (var field in new[] { "ts", "event", "level_from", "level_to", "signal",
            "signal_health", "observed", "budget", "option", "old", "new", "reason",
            "snapshot_age_ms", "expiry_ms" })
            Assert.Contains(field, ev.evidence_json);

        var journalPath = Path.Combine(_dir, "journal.db");
        using var journal = new TorrentJournal(journalPath);
        Assert.True(journal.Append(ev));
        Assert.Equal("watchdog.level_changed", Assert.Single(journal.Query(kind: "watchdog.level_changed")).kind);
    }

    [SkippableFact] public void Watchdog_JournalChangeOnlyNoFlood()
    {
        var cfg = Cfg(engageDwell: 0);
        // Keep the snapshot fresh so this pin measures ladder change-only emission,
        // not the separate stale-release edge event.
        var snap = Snap(connections: 450, maxAge: TimeSpan.FromHours(1));
        var state = WatchdogDwellState.Initial;
        var events = 0;
        for (var i = 0; i < 200; i++)
        {
            var r = Eval(snap, cfg, state, T0.AddMilliseconds(i * 1500));
            if (r.JournalEventKind is not null) events++;
            state = r.NextState;
        }
        Assert.Equal(1, events); // exactly one transition event across 200 evaluations

        var result = Eval(snap, cfg, WatchdogDwellState.Initial, T0);
        var ev = WatchdogJournal.Create("watchdog.level_changed", result, cfg);
        var journalPath = Path.Combine(_dir, "flood.db");
        using var journal = new TorrentJournal(journalPath);
        for (var i = 0; i < 100; i++) journal.Append(ev); // same idempotency key
        Assert.Equal(1, journal.Count()); // dedup, no flood
    }

    [SkippableFact] public void Watchdog_JournalRedactionZeroHits()
    {
        var hostile = "magnet:?xt=urn:btih:ABCDEF&dn=secret&passkey=SUPERSECRETKEY123";
        var result = Eval(Snap(connections: 450), Cfg(engageDwell: 0));
        var ev = WatchdogJournal.Create("watchdog.level_changed", result, Cfg(),
            reason: hostile + " rpc_secret=RPCSECRET987");
        var journalPath = Path.Combine(_dir, "redact.db");
        using var journal = new TorrentJournal(journalPath);
        Assert.True(journal.Append(ev));
        var stored = Assert.Single(journal.Query(kind: "watchdog.level_changed"));
        Assert.DoesNotContain("SUPERSECRETKEY123", stored.evidence_json);
        Assert.DoesNotContain("RPCSECRET987", stored.evidence_json);
        Assert.DoesNotContain("passkey=SUPERSECRETKEY123", stored.evidence_json);
    }

    [SkippableFact] public void Watchdog_Guards_At01GoldenMapsByteEqual()
    {
        const string expected =
"""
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
        Assert.Equal(expected.Replace("\r\n", "\n"), GoldenFor(new TorrentSettings(), isPrivate: false).Replace("\r\n", "\n"));
    }

    [SkippableFact] public void Watchdog_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains("follow-torrent=mem", GoldenFor(new TorrentSettings(), isPrivate: false).Split('\n'));
    }

    [SkippableFact] public void Watchdog_NoHoldReasonsNoLaneNoPerTorrentWrites()
    {
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Equal(0, (int)TorrentHoldReason.None);
        Assert.Equal(7, (int)TorrentHoldReason.ResourceBudgetHold);
        Assert.Equal(13, (int)TorrentHoldReason.GateCooldown);
        // Core WATCHDOG introduces no hold reason and no lane type.
        Assert.Empty(typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog"
                     && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                         || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        foreach (var method in typeof(PeerMaxPeersRead).GetProperties())
            Assert.True(IsInitOnlySetter(method)); // read-only peer values
    }

    [SkippableFact] public void Watchdog_Guards_At13NoAutomationIdRebound()
    {
        var root = FindRepoRoot();
        var legendPath = Path.Combine(root, "docs", "engineering", "FEATURE-ID-LEGEND.md");
        if (!File.Exists(legendPath)) throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: docs/engineering/FEATURE-ID-LEGEND.md");
        var legend = File.ReadAllText(legendPath);
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        // PANEL-WATCHDOG allocation is B1 (legend/Shell scope), not a Core change.
        // The Core watchdog introduces no automation-id-bearing type, so it cannot
        // rebind an existing id (AT-13).
        Assert.Empty(typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog")
            .SelectMany(t => t.GetProperties())
            .Where(p => p.Name.Contains("AutomationId", StringComparison.OrdinalIgnoreCase)));
    }

    [SkippableFact] public void Watchdog_NoPayloadDeletionNoTorrentActions()
    {
        var payload = Path.Combine(_dir, "payload.bin");
        var original = new byte[] { 9, 8, 7, 6, 5 };
        File.WriteAllBytes(payload, original);
        Eval(Snap(connections: 900), Cfg());
        Assert.True(File.Exists(payload));
        Assert.Equal(original, File.ReadAllBytes(payload));
        foreach (var method in typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog")
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
        {
            Assert.False(Regex.IsMatch(method.Name,
                @"\b(Pause|Resume|Delete|Remove|Force|Stop)\b", RegexOptions.IgnoreCase),
                method.Name);
        }
    }

    [SkippableFact] public void Watchdog_NoNewPollingZeroRpc()
    {
        var m = typeof(BrakeEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(4, ps.Length);
        Assert.Equal(typeof(ResourceSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(WatchdogConfig), ps[1].ParameterType);
        Assert.Equal(typeof(WatchdogDwellState), ps[2].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[3].ParameterType);
        foreach (var type in typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog"))
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
            Assert.Empty(type.GetProperties()
                .Where(p => p.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
                         || p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        }
    }
}
