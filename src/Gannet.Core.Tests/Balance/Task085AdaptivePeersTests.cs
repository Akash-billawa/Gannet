using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Balance;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Gannet.Core.Rules;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, AD-85-01): the 40 non-integration
// pins. Method names are the frozen §5 names verbatim (the feature rename and
// the "balance.f4" id do NOT re-freeze the §5 method names). The 24 integration
// pins live in Task085IntegrationTests.cs.
//
// NOTE on the frozen count: AD-85-01 / RESULTS.md state 64 pins (R-85-01..64),
// but the §5 table itself enumerates only R-85-01..62. R-85-63/64 are the two
// re-scope guard pins added here so the 40 + 24 = 64 arithmetic target holds.
public sealed class Task085AdaptivePeersTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task085AdaptivePeersTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "bal085-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private string NewStorePath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");

    private static BalanceConfig Cfg(
        int version = 1, bool master = true,
        double goodSeed = 0.20, double poorSeed = 0.05,
        int engageDwell = 10000, int releaseDwell = 60000,
        int cautiousJ = 3, int restrictedJ = 1,
        int staleHold = 60000, int expiry = 15000)
        => new(version, master, goodSeed, poorSeed, engageDwell, releaseDwell,
            cautiousJ, restrictedJ, staleHold, expiry);

    // Default is a fully GOOD swarm: seedRatio 0.30, uploadBalance 0.50, 2 active.
    private static BalanceSnapshot Snap(
        long? seeders = 30, long? connections = 100,
        long? upload = 500, long? download = 1000, long? active = 2,
        TriBool engine = TriBool.True,
        DateTimeOffset? built = null, TimeSpan? maxAge = null,
        DateTimeOffset? coreAsOf = null,
        DateTimeOffset? seedersAsOf = null, DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? uploadAsOf = null, DateTimeOffset? downloadAsOf = null,
        DateTimeOffset? activeAsOf = null)
    {
        var b = built ?? T0;
        return BalanceSnapshotBuilder.Build(b, maxAge ?? BalanceSnapshotBuilder.DefaultMaxFactAge,
            seeders, connections, upload, download, active, engine,
            coreAsOf: coreAsOf ?? b,
            seedersAsOf: seedersAsOf ?? b, connectionsAsOf: connectionsAsOf ?? b,
            uploadSpeedAsOf: uploadAsOf ?? b, downloadSpeedAsOf: downloadAsOf ?? b,
            activeTorrentsAsOf: activeAsOf ?? b);
    }

    // Every metric poor: seedRatio 0.02, uploadBalance 0.01, 5 active torrents.
    private static BalanceSnapshot PoorSnap(long? active = 5, long? seeders = 2,
        long? upload = 10, long? download = 1000, DateTimeOffset? built = null,
        TimeSpan? maxAge = null)
        => Snap(seeders: seeders, connections: 100, upload: upload, download: download,
            active: active, built: built, maxAge: maxAge);

    private static BalanceResult Eval(BalanceSnapshot s, BalanceConfig c,
        BalanceDwellState? state = null, DateTimeOffset? now = null)
        => BalanceEvaluator.Evaluate(s, c, state ?? BalanceDwellState.Initial, now ?? T0);

    private sealed class FakeSource : IBalanceSnapshotSource
    {
        public event EventHandler<BalanceSnapshot>? SnapshotPublished;
        public void Raise(BalanceSnapshot s) => SnapshotPublished?.Invoke(this, s);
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

    [SkippableFact] public void AdaptivePeers_Config_RoundTripsAllFields()
    {
        var cfg = Cfg(version: 1, master: true, goodSeed: 0.33, poorSeed: 0.07,
            engageDwell: 1111, releaseDwell: 2222, cautiousJ: 4, restrictedJ: 2,
            staleHold: 4444, expiry: 5555);
        var path = NewStorePath();
        var store = new BalanceStore(path);
        Assert.True(store.TrySave(cfg));

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var r = json.RootElement;
        Assert.Equal(1, r.GetProperty("Version").GetInt32());
        Assert.True(r.GetProperty("MasterEnabled").GetBoolean());
        Assert.Equal(0.33, r.GetProperty("GoodSeedRatio").GetDouble());
        Assert.Equal(0.07, r.GetProperty("PoorSeedRatio").GetDouble());
        Assert.Equal(1111, r.GetProperty("EngageDwellMs").GetInt32());
        Assert.Equal(2222, r.GetProperty("ReleaseDwellMs").GetInt32());
        Assert.Equal(4, r.GetProperty("CautiousMaxConcurrent").GetInt32());
        Assert.Equal(2, r.GetProperty("RestrictedMaxConcurrent").GetInt32());
        Assert.Equal(4444, r.GetProperty("StaleHoldMs").GetInt32());
        Assert.Equal(5555, r.GetProperty("ContributionExpiryMs").GetInt32());
        Assert.False(r.TryGetProperty("PieceAvailabilityThreshold", out _)); // AD-85-01 ¶2

        Assert.Equal(cfg, store.Load());
    }

    [SkippableFact] public void AdaptivePeersStore_AtomicWriteVersioned()
    {
        var path = NewStorePath();
        var store = new BalanceStore(path);
        Assert.True(store.TrySave(Cfg(version: 0, cautiousJ: 4)));
        using (var first = JsonDocument.Parse(File.ReadAllText(path)))
            Assert.Equal(1, first.RootElement.GetProperty("Version").GetInt32()); // monotonic floor
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        Assert.True(store.TrySave(Cfg(version: 1, cautiousJ: 5)));
        using (var second = JsonDocument.Parse(File.ReadAllText(path)))
            Assert.Equal(5, second.RootElement.GetProperty("CautiousMaxConcurrent").GetInt32());
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        Assert.True(store.TrySave(Cfg(version: 1, cautiousJ: 6)));
        Assert.Equal(1, store.Load().Version);
        Assert.Equal(6, store.Load().CautiousMaxConcurrent);
    }

    [SkippableFact] public void AdaptivePeersStore_CorruptRejectedNoThrow()
    {
        var path = NewStorePath();
        File.WriteAllText(path, "{ this is deliberately not valid json ");
        var journalPath = Path.Combine(_dir, "corrupt.db");
        using var journal = new TorrentJournal(journalPath);
        var store = new BalanceStore(path, journal);
        var loaded = store.Load();
        Assert.False(loaded.MasterEnabled); // inert
        var events = journal.Query(kind: "balance.invalid_store");
        Assert.NotEmpty(events);
        Assert.Contains("load_inert", events[0].evidence_json);
    }

    [SkippableFact] public void AdaptivePeersStore_MissingAppliesDefaults()
    {
        var path = Path.Combine(_dir, "does-not-exist.json");
        Assert.False(File.Exists(path));
        var loaded = new BalanceStore(path).Load();
        Assert.Equal(BalanceConfig.Default, loaded);
        Assert.True(loaded.MasterEnabled);
        Assert.Equal(0.20, loaded.GoodSeedRatio);
        Assert.Equal(0.05, loaded.PoorSeedRatio);
        Assert.Equal(10000, loaded.EngageDwellMs);
        Assert.Equal(60000, loaded.ReleaseDwellMs);
        Assert.Equal(3, loaded.CautiousMaxConcurrent);
        Assert.Equal(1, loaded.RestrictedMaxConcurrent);
        Assert.Equal(60000, loaded.StaleHoldMs);
        Assert.Equal(15000, loaded.ContributionExpiryMs);

        var result = Eval(Snap(), loaded);
        Assert.Equal(BalanceLevel.Normal, result.Level);
        Assert.Empty(result.Contributions);
    }

    [SkippableFact] public void AdaptivePeers_Config_BoundsEnforced()
    {
        var store = new BalanceStore(NewStorePath());
        Assert.Empty(store.Validate(Cfg()));
        Assert.Contains(store.Validate(Cfg(goodSeed: 1.5)), e => e == "good_seed_ratio_out_of_range");
        Assert.Contains(store.Validate(Cfg(poorSeed: -0.1)), e => e == "poor_seed_ratio_out_of_range");
        Assert.Contains(store.Validate(Cfg(engageDwell: -1)), e => e == "engage_dwell<0");
        Assert.Contains(store.Validate(Cfg(releaseDwell: -1)), e => e == "release_dwell<0");
        Assert.Contains(store.Validate(Cfg(staleHold: -1)), e => e == "stale_hold<0");
        Assert.Contains(store.Validate(Cfg(expiry: -1)), e => e == "expiry<0");
        Assert.Contains(store.Validate(Cfg(cautiousJ: 0)), e => e == "cautious_j<1");
        Assert.Contains(store.Validate(Cfg(restrictedJ: 0)), e => e == "restricted_j<1");
        Assert.False(store.TrySave(Cfg(cautiousJ: 0)));
    }

    [SkippableFact] public void AdaptivePeers_Config_RatioOrderStrict()
    {
        var store = new BalanceStore(NewStorePath());
        Assert.Empty(store.Validate(Cfg(poorSeed: 0.05, goodSeed: 0.20)));
        Assert.Contains(store.Validate(Cfg(poorSeed: 0.20, goodSeed: 0.20)),
            e => e == "ratio_order_not_strict");
        Assert.Contains(store.Validate(Cfg(poorSeed: 0.30, goodSeed: 0.20)),
            e => e == "ratio_order_not_strict");
        Assert.Contains(store.Validate(Cfg(poorSeed: 0.10, goodSeed: 0.05)),
            e => e == "ratio_order_not_strict");
    }

    [SkippableFact] public void AdaptivePeers_InvalidConfigInertNotClamped()
    {
        var bad = Cfg(cautiousJ: 0, restrictedJ: 0);
        var result = Eval(PoorSnap(), bad);
        Assert.Equal(BalanceLevel.Normal, result.Level);
        Assert.Empty(result.Contributions);
        Assert.Equal(BalanceStatus.NotMonitoring, result.Status);
        Assert.Equal("invalid_config", result.Reason);
        // Never a silent clamp: the caller's document is untouched.
        Assert.Equal(0, bad.CautiousMaxConcurrent);
        Assert.Equal(0, bad.RestrictedMaxConcurrent);
        Assert.False(new BalanceStore(NewStorePath()).TrySave(bad));
        Assert.Contains(BalanceDoctor.Cases, c => c.Id == "invalid_config_store");
    }

    [SkippableFact] public void AdaptivePeersStore_NewerVersionInert()
    {
        var path = NewStorePath();
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg(version: BalanceStore.CurrentVersion + 1)));
        var journalPath = Path.Combine(_dir, "newer.db");
        using var journal = new TorrentJournal(journalPath);
        var loaded = new BalanceStore(path, journal).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Contains("newer_version", journal.Query(kind: "balance.invalid_store")[0].evidence_json);
        Assert.Contains(BalanceDoctor.Cases, c => c.Id == "newer_store_version" && c.AutonomyDefault == "AskFirst");
    }

    // ---------- 5.2 Snapshot & signal health (unit subset) ----------

    [SkippableFact] public void AdaptivePeers_PerSignalHealthReported()
    {
        var s = Snap(seedersAsOf: T0.AddSeconds(-61), uploadAsOf: T0.AddSeconds(-61));
        Assert.Equal(SignalHealth.Stale, s.Seeders.Health);
        Assert.Equal(SignalHealth.Available, s.Connections.Health);
        Assert.Equal(SignalHealth.Stale, s.UploadSpeed.Health);
        Assert.Equal(SignalHealth.Available, s.DownloadSpeed.Health);
        Assert.Equal(T0.AddSeconds(-61), s.Seeders.AsOfUtc);
        Assert.False(s.Seeders.CanExertPressure); // stale => no pressure
        Assert.Equal(TriBool.Unknown, s.Seeders.Known); // stale is not "known"
        Assert.Equal(SignalHealth.Unknown, Snap(upload: null).UploadSpeed.Health);
    }

    [SkippableFact] public void AdaptivePeers_NoHealthyWithMissingCoverage()
    {
        // (a) All required signals Unknown => NotMonitoring, never Healthy.
        var none = Eval(Snap(seeders: null, connections: null, upload: null,
            download: null, active: null), Cfg());
        Assert.NotEqual(BalanceStatus.Healthy, none.Status);
        Assert.Equal(BalanceStatus.NotMonitoring, none.Status);
        Assert.Equal(BalanceLevel.Normal, none.Level);
        Assert.Empty(none.Contributions);
        Assert.Equal(5, none.UnknownSignals.Count);

        // (b) One signal missing with the rest Good => Degraded, never Healthy.
        var partial = Eval(Snap(upload: null), Cfg());
        Assert.Equal(BalanceStatus.Degraded, partial.Status);
        Assert.NotEqual(BalanceStatus.Healthy, partial.Status);
        Assert.Contains(partial.UnknownSignals, x => x.StartsWith("uploadSpeed:", StringComparison.Ordinal));
    }

    [SkippableFact] public void AdaptivePeers_SnapshotImmutable()
    {
        var snap = Snap(seeders: 45, connections: 100, upload: 500, download: 1000);
        var before = JsonSerializer.Serialize(snap);
        Eval(snap, Cfg());
        Eval(snap, Cfg(), BalanceDwellState.Initial, T0.AddSeconds(20));
        Assert.Equal(before, JsonSerializer.Serialize(snap));
        Assert.All(typeof(SignalSample).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
        Assert.All(typeof(BalanceSnapshot).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
    }

    // ---------- 5.3 Swarm quality scoring (unit subset) ----------

    [SkippableFact] public void AdaptivePeers_UploadBalanceComputed()
    {
        Assert.Equal(0.25, Snap(upload: 250, download: 1000).UploadBalance);
        Assert.Equal(2.0, Snap(upload: 2000, download: 1000).UploadBalance);
        Assert.Equal(double.MaxValue, Snap(upload: 10, download: 0).UploadBalance);
        Assert.Null(Snap(upload: null).UploadBalance);
        Assert.Null(Snap(download: null).UploadBalance);
        var r = Eval(Snap(upload: 250, download: 1000), Cfg());
        Assert.Equal(0.25, r.UploadBalance);
    }

    // ---------- 5.4 Ladder, hysteresis, dwell ----------

    [SkippableFact] public void AdaptivePeers_LevelsExact()
    {
        Assert.Equal(new[] { "Normal", "Cautious", "Restricted" }, Enum.GetNames<BalanceLevel>());
        Assert.Equal(0, (int)BalanceLevel.Normal);
        Assert.Equal(1, (int)BalanceLevel.Cautious);
        Assert.Equal(2, (int)BalanceLevel.Restricted);
        Assert.Equal(new[] { "Poor", "Mixed", "Good" }, Enum.GetNames<SwarmQuality>());
    }

    [SkippableFact] public void AdaptivePeers_EngageCautiousDwell()
    {
        var cfg = Cfg(engageDwell: 10000);
        var snap = PoorSnap(active: 2); // poor, but not many torrents
        var r1 = Eval(snap, cfg, BalanceDwellState.Initial, T0);
        Assert.Equal(BalanceLevel.Normal, r1.Level);
        var r2 = Eval(snap, cfg, r1.NextState, T0.AddMilliseconds(9999));
        Assert.Equal(BalanceLevel.Normal, r2.Level);
        var r3 = Eval(snap, cfg, r2.NextState, T0.AddMilliseconds(10000));
        Assert.Equal(BalanceLevel.Cautious, r3.Level);
        Assert.Equal(3, r3.Contributions[BalanceEvaluator.OptionConcurrent]);
    }

    [SkippableFact] public void AdaptivePeers_EngageRestrictedDwell()
    {
        var cfg = Cfg(engageDwell: 10000);
        var snap = PoorSnap(active: 5); // poor AND many torrents
        var r1 = Eval(snap, cfg, BalanceDwellState.Initial, T0);
        Assert.Equal(BalanceLevel.Normal, r1.Level);
        var r2 = Eval(snap, cfg, r1.NextState, T0.AddMilliseconds(10000));
        Assert.Equal(BalanceLevel.Restricted, r2.Level);
        Assert.Equal(1, r2.Contributions[BalanceEvaluator.OptionConcurrent]);
    }

    [SkippableFact] public void AdaptivePeers_ReleaseDwell()
    {
        var cfg = Cfg(releaseDwell: 60000);
        // Long maxAge so the long dwell advance is not a stale-release.
        var snap = Snap(maxAge: TimeSpan.FromHours(1));
        var cautious = new BalanceDwellState(Level: BalanceLevel.Cautious, ReleaseSince: T0);
        var early = Eval(snap, cfg, cautious, T0.AddMilliseconds(59999));
        Assert.Equal(BalanceLevel.Cautious, early.Level);
        var due = Eval(snap, cfg, cautious, T0.AddMilliseconds(60000));
        Assert.Equal(BalanceLevel.Normal, due.Level);
        Assert.Empty(due.Contributions);
    }

    [SkippableFact] public void AdaptivePeers_StepwiseReleaseOnly()
    {
        var cfg = Cfg(releaseDwell: 1000);
        var snap = Snap(maxAge: TimeSpan.FromHours(1));
        var restricted = new BalanceDwellState(Level: BalanceLevel.Restricted, ReleaseSince: T0);
        var first = Eval(snap, cfg, restricted, T0.AddMilliseconds(2000));
        Assert.Equal(BalanceLevel.Cautious, first.Level); // Restricted -> Cautious, never straight to Normal
        // AD-84-02 ¶3 / AD-85-01 persist-dwell: feed the ACTUAL next state one tick
        // later. releaseSince is preserved, so the next step needs no re-wait.
        var chained = Eval(snap, cfg, first.NextState, T0.AddMilliseconds(3000));
        Assert.Equal(BalanceLevel.Normal, chained.Level);
        var cautious = new BalanceDwellState(Level: BalanceLevel.Cautious, ReleaseSince: T0);
        var second = Eval(snap, cfg, cautious, T0.AddMilliseconds(2000));
        Assert.Equal(BalanceLevel.Normal, second.Level);
    }

    [SkippableFact] public void AdaptivePeers_HysteresisNoBoundaryFlap()
    {
        var cfg = Cfg(poorSeed: 0.05, goodSeed: 0.20, engageDwell: 100, releaseDwell: 100);
        var r = Eval(PoorSnap(active: 2), cfg, BalanceDwellState.Initial, T0);
        r = Eval(PoorSnap(active: 2), cfg, r.NextState, T0.AddMilliseconds(100));
        Assert.Equal(BalanceLevel.Cautious, r.Level);

        // seedRatio 0.08 / 0.12 is inside the strict Poor..Good deadband: Mixed.
        var held = r;
        for (var i = 1; i <= 50; i++)
            held = Eval(Snap(seeders: i % 2 == 0 ? 8 : 12), cfg, held.NextState,
                T0.AddMilliseconds(100 + i * 100));
        Assert.Equal(BalanceLevel.Cautious, held.Level);

        var low = Eval(Snap(seeders: 30), cfg, held.NextState, T0.AddMilliseconds(5200));
        Assert.Equal(BalanceLevel.Cautious, low.Level); // release dwell not yet met
        var released = Eval(Snap(seeders: 30), cfg, low.NextState, T0.AddMilliseconds(5300));
        Assert.Equal(BalanceLevel.Normal, released.Level);
    }

    [SkippableFact] public void AdaptivePeers_DwellStateInjectedDeterministic()
    {
        var cfg = Cfg(engageDwell: 1000);
        var snap = PoorSnap(active: 2);
        var a = Eval(snap, cfg, BalanceDwellState.Initial, T0.AddMilliseconds(500));
        var b = Eval(snap, cfg, BalanceDwellState.Initial, T0.AddMilliseconds(500));
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));
        Assert.Equal(a.NextState, b.NextState);

        var primed = new BalanceDwellState(PoorSince: T0.AddMilliseconds(-600));
        var c = Eval(snap, cfg, primed, T0.AddMilliseconds(500));
        Assert.Equal(BalanceLevel.Cautious, c.Level);
    }

    [SkippableFact] public void AdaptivePeers_JitterTransitionsBounded()
    {
        // S1: 500 evaluations oscillating around the poor threshold. Independent
        // expected bound: 2 transitions; the deadband resets dwell, so 0 occurs.
        var cfg = Cfg(engageDwell: 10000, releaseDwell: 10000);
        var state = BalanceDwellState.Initial;
        var transitions = 0;
        var journalEvents = 0;
        var last = BalanceLevel.Normal;
        for (var i = 0; i < 500; i++)
        {
            var s = i % 2 == 0 ? PoorSnap(active: 2) : Snap(seeders: 10); // poor / deadband
            var r = Eval(s, cfg, state, T0.AddMilliseconds(i * 1500));
            if (r.Level != last) { transitions++; last = r.Level; }
            if (r.JournalEventKind is not null) journalEvents++;
            state = r.NextState;
        }
        Assert.Equal(0, transitions);
        Assert.True(transitions <= 2);
        Assert.Equal(0, journalEvents); // no per-evaluation flood
    }

    [SkippableFact] public void AdaptivePeers_TransitionsJournaledWithReasons()
    {
        var cfg = Cfg(engageDwell: 0);
        var r = Eval(PoorSnap(active: 2), cfg, BalanceDwellState.Initial, T0);
        Assert.Equal(BalanceLevel.Cautious, r.Level);
        Assert.Equal("balance.level_changed", r.JournalEventKind);
        Assert.Contains("seedRatio=0.02", r.Reason, StringComparison.Ordinal);
        Assert.Contains("activeTorrents=2", r.Reason, StringComparison.Ordinal);
        Assert.True(BalanceJournalKinds.IsBalanceKind(r.JournalEventKind!));
    }

    [SkippableFact] public void AdaptivePeers_LadderAnalogous()
    {
        var cfg = Cfg(engageDwell: 0);
        // Each of the three thresholds independently drives the same ladder.
        var seedPoor = Eval(Snap(seeders: 2, upload: 500, download: 1000, active: 2), cfg);
        Assert.Equal(SwarmQuality.Poor, seedPoor.Score);
        Assert.Equal(BalanceLevel.Cautious, seedPoor.Level);

        var uploadPoor = Eval(Snap(seeders: 30, upload: 10, download: 1000, active: 2), cfg);
        Assert.Equal(SwarmQuality.Poor, uploadPoor.Score);
        Assert.Equal(BalanceLevel.Cautious, uploadPoor.Level);

        var activePoor = Eval(Snap(seeders: 30, upload: 500, download: 1000, active: 5), cfg);
        Assert.Equal(SwarmQuality.Poor, activePoor.Score);
        Assert.Equal(BalanceLevel.Restricted, activePoor.Level);
    }

    // ---------- 5.7 UI view-model pins (data contract from Core) ----------

    [SkippableFact] public void AdaptivePeersPanel_StatusBadgeNeverHealthyOnUnknown()
    {
        var unknown = Eval(Snap(upload: null), Cfg());
        Assert.NotEqual(BalanceStatus.Healthy, unknown.Status);
        Assert.Equal(BalanceStatus.Degraded, unknown.Status);
        var healthy = Eval(Snap(), Cfg());
        Assert.Equal(BalanceStatus.Healthy, healthy.Status);
        Assert.Contains(Enum.GetNames<BalanceStatus>(), s => s == healthy.Status.ToString());
    }

    [SkippableFact] public void AdaptivePeersPanel_LevelAndContribution()
    {
        var r = Eval(PoorSnap(active: 2), Cfg(engageDwell: 0));
        Assert.Equal(BalanceLevel.Cautious, r.Level);
        var contribution = Assert.Single(r.Contributions);
        Assert.Equal(BalanceEvaluator.OptionConcurrent, contribution.Key);
        Assert.Equal(3, contribution.Value);
    }

    [SkippableFact] public void AdaptivePeersPanel_SignalTableAvailability()
    {
        var s = Snap(seeders: 30, connections: 100, upload: 500, download: 1000, active: 2,
            seedersAsOf: T0.AddSeconds(-1), uploadAsOf: T0.AddSeconds(-2));
        var r = Eval(s, Cfg());
        Assert.Equal(SignalHealth.Available, s.Seeders.Health);
        Assert.Equal(SignalHealth.Available, s.UploadSpeed.Health);
        Assert.Equal(T0.AddSeconds(-2), s.UploadSpeed.AsOfUtc);
        Assert.Empty(r.UnknownSignals);
    }

    [SkippableFact] public void AdaptivePeersPanel_SwarmQualityMetrics()
    {
        var good = Eval(Snap(), Cfg());
        Assert.Equal(0.30, good.SeedRatio);
        Assert.Equal(0.50, good.UploadBalance);
        Assert.Equal(2, good.ObservedActiveTorrents);
        Assert.Equal(SwarmQuality.Good, good.Score);
        var poor = Eval(PoorSnap(), Cfg());
        Assert.Equal(SwarmQuality.Poor, poor.Score);
    }

    [SkippableFact] public void AdaptivePeersPanel_EffectiveClickThroughToC1()
    {
        var c = new BalanceContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 2 },
            T0, 15000));
        var contribution = c.GetCurrentContribution();
        Assert.NotNull(contribution);
        Assert.Equal("balance.f4", contribution!.SourceId);
        Assert.Equal(ContributorPriorityClass.SOFT, contribution.PriorityClass);
    }

    [SkippableFact] public void AdaptivePeersPanel_HonestLimitsAndSettingsValidation()
    {
        Assert.Equal(21000, BalanceTiming.EndToEndLatencyBoundMs);
        Assert.Equal(BalanceTiming.ObserverPollMaxMs + BalanceTiming.EngageDwellMaxMs
            + BalanceTiming.C1DebounceMaxMs + BalanceTiming.DriverMaxMs + BalanceTiming.ApplyMaxMs,
            BalanceTiming.EndToEndLatencyBoundMs);
        Assert.Contains("~21s", BalanceTiming.EndToEndLatencyBoundDescription);
        Assert.Contains("no new polling", BalanceFacts.HonestLimitsDisclosure, StringComparison.OrdinalIgnoreCase);
        var store = new BalanceStore(NewStorePath());
        Assert.Contains(store.Validate(Cfg(cautiousJ: 0)), e => e == "cautious_j<1");
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    [SkippableFact] public void AdaptivePeers_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.Equal(8, BalanceDoctor.Cases.Count);
        foreach (var c in BalanceDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Test), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.AutonomyDefault), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Summary), c.Id);
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        foreach (var id in new[] { "required_signal_unavailable", "snapshots_stale",
            "swarm_quality_poor", "invalid_config_store", "disabled_while_expected",
            "resolver_inert", "restriction_held_no_pressure", "newer_store_version" })
            Assert.Contains(BalanceDoctor.Cases, c => c.Id == id);
    }

    [SkippableFact] public void AdaptivePeers_JournalEventsRequiredFields()
    {
        var result = Eval(PoorSnap(active: 2), Cfg(engageDwell: 0));
        var ev = BalanceJournal.Create("balance.level_changed", result, Cfg(),
            signal: "seeders", option: BalanceEvaluator.OptionConcurrent,
            oldValue: 0, newValue: 3, reason: "poor");
        Assert.NotEmpty(ev.event_id);
        Assert.NotEmpty(ev.ts_utc);
        foreach (var field in new[] { "ts", "event", "level_from", "level_to", "signal",
            "signal_health", "observed", "threshold", "option", "old", "new", "reason",
            "snapshot_age_ms", "expiry_ms" })
            Assert.Contains(field, ev.evidence_json);

        var journalPath = Path.Combine(_dir, "journal.db");
        using var journal = new TorrentJournal(journalPath);
        Assert.True(journal.Append(ev));
        Assert.Equal("balance.level_changed", Assert.Single(journal.Query(kind: "balance.level_changed")).kind);
        Assert.Contains("balance.signal_restored", BalanceJournalKinds.All);
    }

    [SkippableFact] public void AdaptivePeers_JournalChangeOnlyNoFlood()
    {
        var cfg = Cfg(engageDwell: 0);
        var snap = PoorSnap(active: 2, maxAge: TimeSpan.FromHours(1));
        var state = BalanceDwellState.Initial;
        var events = 0;
        for (var i = 0; i < 200; i++)
        {
            var r = Eval(snap, cfg, state, T0.AddMilliseconds(i * 1500));
            if (r.JournalEventKind is not null) events++;
            state = r.NextState;
        }
        Assert.Equal(1, events); // exactly one transition event across 200 evaluations

        var result = Eval(PoorSnap(active: 2), Cfg(engageDwell: 0));
        var ev = BalanceJournal.Create("balance.level_changed", result, cfg);
        var journalPath = Path.Combine(_dir, "flood.db");
        using var journal = new TorrentJournal(journalPath);
        for (var i = 0; i < 100; i++) journal.Append(ev); // same idempotency key
        Assert.Equal(1, journal.Count());
    }

    [SkippableFact] public void AdaptivePeers_JournalRedactionZeroHits()
    {
        var hostile = "magnet:?xt=urn:btih:ABCDEF&dn=secret&passkey=SUPERSECRETKEY123";
        var result = Eval(PoorSnap(active: 2), Cfg(engageDwell: 0));
        var ev = BalanceJournal.Create("balance.level_changed", result, Cfg(),
            reason: hostile + " rpc_secret=RPCSECRET987");
        var journalPath = Path.Combine(_dir, "redact.db");
        using var journal = new TorrentJournal(journalPath);
        Assert.True(journal.Append(ev));
        var stored = Assert.Single(journal.Query(kind: "balance.level_changed"));
        Assert.DoesNotContain("SUPERSECRETKEY123", stored.evidence_json);
        Assert.DoesNotContain("RPCSECRET987", stored.evidence_json);
        Assert.DoesNotContain("passkey=SUPERSECRETKEY123", stored.evidence_json);
    }

    [SkippableFact] public void AdaptivePeers_Guards_At01GoldenMapsByteEqual()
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

    [SkippableFact] public void AdaptivePeers_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains("follow-torrent=mem", GoldenFor(new TorrentSettings(), isPrivate: false).Split('\n'));
    }

    [SkippableFact] public void AdaptivePeers_NoHoldReasonsNoLaneNoPerTorrentWrites()
    {
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Equal(0, (int)TorrentHoldReason.None);
        Assert.Equal(7, (int)TorrentHoldReason.ResourceBudgetHold);
        Assert.Equal(13, (int)TorrentHoldReason.GateCooldown);
        Assert.Empty(typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance"
                     && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                         || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        foreach (var p in typeof(BalanceSnapshot).GetProperties())
            Assert.True(IsInitOnlySetter(p)); // read-only narrow-key observations
    }

    [SkippableFact] public void AdaptivePeers_Guards_At13NoAutomationIdRebound()
    {
        var root = FindRepoRoot();
        var legendPath = Path.Combine(root, "docs", "engineering", "FEATURE-ID-LEGEND.md");
        if (!File.Exists(legendPath)) throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: docs/engineering/FEATURE-ID-LEGEND.md");
        var legend = File.ReadAllText(legendPath);
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance")
            .SelectMany(t => t.GetProperties())
            .Where(p => p.Name.Contains("AutomationId", StringComparison.OrdinalIgnoreCase)));
    }

    [SkippableFact] public void AdaptivePeers_NoPayloadDeletionNoTorrentActions()
    {
        var payload = Path.Combine(_dir, "payload.bin");
        var original = new byte[] { 9, 8, 7, 6, 5 };
        File.WriteAllBytes(payload, original);
        Eval(PoorSnap(), Cfg());
        Assert.True(File.Exists(payload));
        Assert.Equal(original, File.ReadAllBytes(payload));
        foreach (var method in typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance")
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
        {
            Assert.False(Regex.IsMatch(method.Name,
                @"\b(Pause|Resume|Delete|Remove|Force|Stop)\b", RegexOptions.IgnoreCase),
                method.Name);
        }
    }

    [SkippableFact] public void AdaptivePeers_NoNewPollingZeroRpc()
    {
        var m = typeof(BalanceEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(4, ps.Length);
        Assert.Equal(typeof(BalanceSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(BalanceConfig), ps[1].ParameterType);
        Assert.Equal(typeof(BalanceDwellState), ps[2].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[3].ParameterType);
        foreach (var type in typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance"))
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
            Assert.Empty(type.GetProperties()
                .Where(p => p.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
                         || p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        }
        var builderParams = typeof(BalanceSnapshotBuilder).GetMethod("Build")!.GetParameters();
        Assert.DoesNotContain(builderParams, p => p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(builderParams, p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- AD-85-01 re-scope guards (frozen 64-pin arithmetic, §5 table gap) ----------

    // R-85-63 (AD-85-01 lever re-scope): poor quality lowers -j ONLY.
    [SkippableFact] public void AdaptivePeers_ConcurrentLeverOnly()
    {
        var r = Eval(PoorSnap(active: 5), Cfg(engageDwell: 0));
        Assert.Equal(BalanceLevel.Restricted, r.Level);
        var contribution = Assert.Single(r.Contributions);
        Assert.Equal("max-concurrent-downloads", contribution.Key);
        Assert.Equal(1, contribution.Value);
        Assert.False(r.HasContribution("max-overall-download-limit"));
        Assert.False(r.HasContribution("max-overall-upload-limit"));
    }

    // R-85-64 (AD-85-01 ¶5): only Observer narrow keys; bitfield/getPeers forbidden.
    [SkippableFact] public void AdaptivePeers_OnlyNarrowKeysNoBitfieldNoGetPeers()
    {
        var scheduler = new ObserverPollScheduler();
        Assert.True(scheduler.RequestsForbiddenKey("bitfield"));
        Assert.True(scheduler.RequestsForbiddenKey("getPeers"));
        foreach (var key in new[] { "numSeeders", "connections", "uploadSpeed", "downloadSpeed" })
        {
            Assert.Contains(key, scheduler.NarrowKeys);
            Assert.False(scheduler.RequestsForbiddenKey(key));
        }
        Assert.Contains("numSeeders", BalanceNarrowKeys.Consumed);
        Assert.DoesNotContain("bitfield", BalanceNarrowKeys.Consumed);
        Assert.DoesNotContain("getPeers", BalanceNarrowKeys.Consumed);
    }
}
