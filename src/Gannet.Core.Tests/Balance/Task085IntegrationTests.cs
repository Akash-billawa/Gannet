using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Balance;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Gannet.Core.Rules;

namespace Gannet.Core.Tests.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, §5): the 24 FROZEN integration pins
// — exactly R-85-09..15, 19, 20, 22, 23, 24, 35..46 (7 + 5 + 12 = 24).
// The other 40 pins live in Task085AdaptivePeersTests.cs.
public sealed class Task085IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task085IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "bal085-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private static BalanceConfig Cfg(
        int version = 1, bool master = true,
        double goodSeed = 0.20, double poorSeed = 0.05,
        int engageDwell = 10000, int releaseDwell = 60000,
        int cautiousJ = 3, int restrictedJ = 1,
        int staleHold = 60000, int expiry = 15000)
        => new(version, master, goodSeed, poorSeed, engageDwell, releaseDwell,
            cautiousJ, restrictedJ, staleHold, expiry);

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

    private static BalanceSnapshot PoorSnap(long? active = 5, long? seeders = 2,
        long? upload = 10, long? download = 1000, DateTimeOffset? built = null,
        TimeSpan? maxAge = null)
        => Snap(seeders: seeders, connections: 100, upload: upload, download: download,
            active: active, built: built, maxAge: maxAge);

    private static BalanceResult Eval(BalanceSnapshot s, BalanceConfig c,
        BalanceDwellState? state = null, DateTimeOffset? now = null)
        => BalanceEvaluator.Evaluate(s, c, state ?? BalanceDwellState.Initial, now ?? T0);

    private static bool IsInitOnlySetter(PropertyInfo p)
    {
        var setter = p.SetMethod;
        if (setter is null) return true;
        return setter.ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
    }

    private sealed class FakeSource : IBalanceSnapshotSource
    {
        public event EventHandler<BalanceSnapshot>? SnapshotPublished;
        public void Raise(BalanceSnapshot s) => SnapshotPublished?.Invoke(this, s);
    }

    private sealed class HardProvider : ICapContributorProvider
    {
        private readonly CapContributor _c;
        public HardProvider(string id, CapContributor c) { SourceId = id; _c = c; }
        public string SourceId { get; }
        public ContributorPriorityClass PriorityClass => ContributorPriorityClass.HARD;
        public CapContributor? GetCurrentContribution() => _c;
        public event EventHandler<CapContributor?>? ContributionChanged { add { } remove { } }
    }

    // ---------- 5.2 Snapshot & signal health (integration set) ----------

    [Fact] public void AdaptivePeers_FrozenCompositeWithProvenance()
    {
        var b = T0.AddSeconds(-1);
        var s = Snap(seeders: 30, connections: 100, upload: 500, download: 1000, active: 2,
            built: b, seedersAsOf: b.AddMilliseconds(-200), uploadAsOf: b.AddMilliseconds(-500),
            downloadAsOf: T0, activeAsOf: T0);
        Assert.Equal(b, s.BuiltAtUtc);
        Assert.Equal(BalanceSnapshotBuilder.DefaultMaxFactAge, s.MaxFactAge);
        Assert.Equal(b.AddMilliseconds(-200), s.Seeders.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-500), s.UploadSpeed.AsOfUtc);
        Assert.Equal(T0, s.DownloadSpeed.AsOfUtc);
        var a = Eval(s, Cfg());
        var again = Eval(s, Cfg());
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(again));
    }

    [Fact] public void AdaptivePeers_EvaluatorIsPureDeterministic()
    {
        var m = typeof(BalanceEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(4, ps.Length);
        Assert.Equal(typeof(BalanceSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(BalanceConfig), ps[1].ParameterType);
        Assert.Equal(typeof(BalanceDwellState), ps[2].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[3].ParameterType);

        var s = Snap(seeders: 2, active: 5);
        var cfg = Cfg();
        var before = JsonSerializer.Serialize(s);
        var r1 = Eval(s, cfg, BalanceDwellState.Initial, T0);
        var r2 = Eval(s, cfg, BalanceDwellState.Initial, T0);
        Assert.Equal(JsonSerializer.Serialize(r1), JsonSerializer.Serialize(r2));
        Assert.Equal(before, JsonSerializer.Serialize(s)); // no live read/mutation
    }

    [Fact] public void AdaptivePeers_UnknownNeverHealthy()
    {
        // HONESTY CORE (R-85-11): an Unknown signal exerts NO pressure and can
        // never yield Healthy. Absence of evidence is not a clean bill of health.
        var unknown = Eval(Snap(seeders: null, connections: null, upload: null,
            download: null, active: null), Cfg());
        Assert.NotEqual(BalanceStatus.Healthy, unknown.Status);
        Assert.Equal(BalanceStatus.NotMonitoring, unknown.Status);
        Assert.Equal(BalanceLevel.Normal, unknown.Level);
        Assert.Empty(unknown.Contributions);

        // A single missing narrow-key signal is Degraded, still never Healthy.
        var partial = Eval(Snap(upload: null), Cfg());
        Assert.Equal(BalanceStatus.Degraded, partial.Status);
        Assert.NotEqual(BalanceStatus.Healthy, partial.Status);
    }

    [Fact] public void AdaptivePeers_PeerListUnknownDegrades()
    {
        // AD-85-01 re-scope: there is no peer list (bitfield/getPeers forbidden).
        // The frozen pin maps to a required Observer narrow-key signal becoming
        // unavailable: status is Degraded with a Doctor case, never Healthy.
        var r = Eval(Snap(upload: null), Cfg());
        Assert.Equal(BalanceStatus.Degraded, r.Status);
        Assert.NotEqual(BalanceStatus.Healthy, r.Status);
        Assert.Equal(BalanceLevel.Normal, r.Level); // Unknown => no pressure
        Assert.Empty(r.Contributions);
        Assert.Contains(r.UnknownSignals, x => x.StartsWith("uploadSpeed:", StringComparison.Ordinal));
        Assert.Contains(BalanceDoctor.Cases, c => c.Id == "required_signal_unavailable");
    }

    [Fact] public void AdaptivePeers_AggregateCountsFromSnapshot()
    {
        var s = Snap(seeders: 30, connections: 100, active: 4);
        Assert.Equal(0.30, s.SeedRatio);
        var r = Eval(s, Cfg(engageDwell: 0));
        Assert.Equal(0.30, r.SeedRatio);
        Assert.Equal(4, r.ObservedActiveTorrents);
        // The builder takes only values/provenance — no engine handle or RPC client.
        var ps = typeof(BalanceSnapshotBuilder).GetMethod("Build")!.GetParameters();
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact] public void AdaptivePeers_StaleHoldThenRelease()
    {
        var cfg = Cfg(staleHold: 10000);
        var stale = Snap(built: T0, maxAge: TimeSpan.FromSeconds(1));
        var cautious = new BalanceDwellState(Level: BalanceLevel.Cautious, PoorSince: T0);
        var hold = Eval(stale, cfg, cautious, T0.AddSeconds(2));
        Assert.True(stale.IsCoreStale(T0.AddSeconds(2)));
        Assert.Equal("stale_hold", hold.Reason);
        Assert.Equal(BalanceLevel.Cautious, hold.Level); // held, not silently released
        Assert.True(hold.HasContribution(BalanceEvaluator.OptionConcurrent));

        var release = Eval(stale, cfg, hold.NextState, T0.AddSeconds(12));
        Assert.Equal("stale_release", release.Reason);
        Assert.Equal(BalanceLevel.Normal, release.Level);
        Assert.Empty(release.Contributions);
        Assert.Equal("balance.stale_release", release.JournalEventKind);
        Assert.Contains(BalanceDoctor.Cases, c => c.Id == "snapshots_stale");
    }

    [Fact] public void AdaptivePeers_EngineDownIdleNoContribution()
    {
        var down = Snap(seeders: 2, connections: 100, upload: 10, download: 1000,
            active: 5, engine: TriBool.False);
        var r = Eval(down, Cfg(engageDwell: 0));
        Assert.Equal(BalanceStatus.Idle, r.Status);
        Assert.Equal(BalanceLevel.Normal, r.Level);
        Assert.Empty(r.Contributions);
        Assert.Equal("engine_idle", r.Reason);

        var unknownEngine = Eval(Snap(engine: TriBool.Unknown), Cfg(engageDwell: 0));
        Assert.Equal(BalanceStatus.NotMonitoring, unknownEngine.Status);
        Assert.Empty(unknownEngine.Contributions);
    }

    // ---------- 5.3 Swarm quality scoring (integration set) ----------

    [Fact] public void AdaptivePeers_SeedRatioComputed()
    {
        // AD-85-01: seedRatio = numSeeders / connections (Gannet-derived, zero RPC).
        Assert.Equal(0.2, Snap(seeders: 20, connections: 100).SeedRatio);
        Assert.Equal(0.5, Snap(seeders: 1, connections: 2).SeedRatio);
        Assert.Null(Snap(seeders: 10, connections: 0).SeedRatio); // zero denom => not comparable
        Assert.Null(Snap(seeders: null).SeedRatio);
        var r = Eval(Snap(seeders: 20, connections: 100), Cfg());
        Assert.Equal(0.2, r.SeedRatio);
    }

    [Fact] public void AdaptivePeers_PieceAvailabilityComputed()
    {
        // RETAINED-UNMAPPED per AD-85-01: bitfield signal dropped; test kept per 0.83 Q-83-10; counts toward 2075+64
        // AD-85-01 ¶2 removed pieceAvailability entirely (ObserverPollScheduler
        // forbids bitfield). The frozen pin is retained only to preserve the
        // 64-pin arithmetic; it asserts the ABSENCE of any piece-availability
        // surface rather than a computation that no longer exists.
        Assert.DoesNotContain(typeof(BalanceSnapshot).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(BalanceConfig).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance").Select(t => t.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.True(new ObserverPollScheduler().RequestsForbiddenKey("bitfield"));
    }

    [Fact] public void AdaptivePeers_PoorScoreIfAnyBelowThreshold()
    {
        Assert.Equal(SwarmQuality.Poor, Eval(Snap(seeders: 2), Cfg()).Score);
        Assert.Equal(SwarmQuality.Poor, Eval(Snap(upload: 10), Cfg()).Score);
        Assert.Equal(SwarmQuality.Poor, Eval(Snap(active: 5), Cfg()).Score);
        var r = Eval(PoorSnap(active: 2), Cfg(engageDwell: 0));
        Assert.Equal(BalanceLevel.Cautious, r.Level);
        Assert.True(r.HasContribution(BalanceEvaluator.OptionConcurrent));
    }

    [Fact] public void AdaptivePeers_GoodScoreIfAllAboveThreshold()
    {
        Assert.Equal(SwarmQuality.Good, Eval(Snap(), Cfg()).Score);
        // 0.10 sits inside the strict (0.05, 0.20) hysteresis deadband => Mixed.
        Assert.Equal(SwarmQuality.Mixed, Eval(Snap(seeders: 10), Cfg()).Score);
        Assert.Equal(BalanceLevel.Normal, Eval(Snap(), Cfg(engageDwell: 0)).Level);
    }

    [Fact] public void AdaptivePeers_PeerListsReadOnly()
    {
        // AD-85-01 re-scope: narrow-key observations are read-only and the
        // controller writes no per-torrent option (R-85-24 retained name).
        foreach (var p in typeof(BalanceSnapshot).GetProperties())
            Assert.True(IsInitOnlySetter(p));
        foreach (var type in typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance"))
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                foreach (var forbidden in new[] { "SetOption", "ChangeOption", "WriteOption", "BtMaxPeers", "Restart" })
                    Assert.DoesNotContain(forbidden, m.Name, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain(typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance").Select(t => t.Name),
            n => n.Contains("Peer", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.5 SOFT semantics (integration set) ----------

    [Fact] public void AdaptivePeers_RegistersAsSoftContributor()
    {
        var c = new BalanceContributor();
        Assert.Equal("balance.f4", c.SourceId);
        Assert.Equal("balance.f4", BalanceContributor.SourceIdValue);
        Assert.Equal(ContributorPriorityClass.SOFT, c.PriorityClass);
        Assert.False(c.IsRegistered);
        Assert.Null(c.GetCurrentContribution());
        c.SetRegistered(true);
        Assert.True(c.IsRegistered); // Registered reported separately from contribution value
        Assert.Null(c.GetCurrentContribution());
    }

    [Fact] public void AdaptivePeers_NormalNoContribution()
    {
        var source = new FakeSource();
        var c = new BalanceContributor();
        var service = new BalanceService(source, c, Cfg(), () => T0);
        source.Raise(Snap());
        Assert.Equal(BalanceLevel.Normal, service.LastResult!.Level);
        Assert.Empty(service.LastResult.Contributions);
        Assert.Null(c.GetCurrentContribution()); // 0 / omit = no contribution
        Assert.False(c.Publish(new Dictionary<string, long>(), T0, 15000));
    }

    [Fact] public void AdaptivePeers_EmitsRawBytesNoSuffix()
    {
        var c = new BalanceContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 8 },
            T0, 15000, reason: "balance.f4"));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(8, contribution.MaxConcurrentDownloads);
        Assert.IsType<int>(contribution.MaxConcurrentDownloads);
        Assert.Equal(0, contribution.MaxOverallDownloadLimit);
        Assert.Equal(0, contribution.MaxOverallUploadLimit);
        foreach (var suffix in new[] { "KiB", "MiB", "GiB", "KB", "MB", "GB", "bps", "B/s", "bytes" })
            Assert.DoesNotContain(suffix, contribution.ReasonString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void AdaptivePeers_SoftNeverRaises()
    {
        var resolver = new CapResolver();
        var hard = new HardProvider("hard.user", new CapContributor("hard.user",
            ContributorPriorityClass.HARD, MaxOverallDownloadLimit: 100, MaxOverallUploadLimit: 0,
            MaxConcurrentDownloads: 1, Timestamp: T0));
        resolver.Register(hard);
        var balance = new BalanceContributor();
        balance.SetRegistered(true);
        resolver.Register(balance);
        Assert.True(balance.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 3 },
            T0, 15000));
        var effective = resolver.GetEffectiveCaps(T0);
        Assert.Equal(1, effective.MaxConcurrentDownloads.Value); // SOFT 3 cannot raise above HARD 1
    }

    [Fact] public void AdaptivePeers_EmitsChangeOnlyOnValueChange()
    {
        var c = new BalanceContributor();
        c.SetRegistered(true);
        var events = 0;
        CapContributor? last = null;
        c.ContributionChanged += (_, e) => { events++; last = e; };

        var v1 = new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 3 };
        Assert.True(c.Publish(v1, T0, 15000));
        Assert.Equal(1, events);
        Assert.NotNull(last);
        Assert.False(c.Publish(new Dictionary<string, long>(v1), T0.AddSeconds(1), 15000));
        Assert.Equal(1, events); // same value / new timestamp is not a change
        Assert.True(c.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 1 }, T0, 15000));
        Assert.Equal(2, events);
        Assert.Equal(1, last!.MaxConcurrentDownloads);
    }

    [Fact] public void AdaptivePeers_ActiveWithdrawalNotExpiryDependent()
    {
        var c = new BalanceContributor();
        c.SetRegistered(true);
        var events = new List<CapContributor?>();
        c.ContributionChanged += (_, e) => events.Add(e);
        Assert.True(c.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 3 },
            T0, 15000));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(T0.AddSeconds(15), contribution.ExpiresAt); // belt-and-braces

        c.Withdraw(); // active withdrawal, long before expiry
        Assert.Null(c.GetCurrentContribution());
        Assert.Equal(2, events.Count);
        Assert.NotNull(events[0]);
        Assert.Null(events[1]);
        Assert.True(c.IsRegistered); // withdrawal does not unregister
    }

    // ---------- 5.6 Production wiring & lifecycle (integration set) ----------

    [Fact] public void AdaptivePeers_ProductionCompositionRootWired()
    {
        // Core-side composition root: instantiated once, SUBSCRIBES to the
        // snapshot source, evaluates and publishes to C1. The shipped-app host
        // binding (DP-09) is a Shell concern outside this Core slice.
        var source = new FakeSource();
        var contributor = new BalanceContributor();
        var resolver = new CapResolver();
        var service = new BalanceService(source, contributor, Cfg(engageDwell: 0), () => T0, resolver);
        Assert.True(service.IsSubscribed);
        source.Raise(PoorSnap(active: 2));
        Assert.Equal(1, service.EvaluationCount);
        Assert.NotNull(service.LastResult);
        Assert.Equal("balance.f4", contributor.SourceId);
        Assert.True(contributor.IsRegistered);
        Assert.NotNull(contributor.GetCurrentContribution());
        Assert.Equal(3, contributor.GetCurrentContribution()!.MaxConcurrentDownloads);
    }

    [Fact] public void AdaptivePeers_RidesObserverCadenceNoNewLoop()
    {
        var source = new FakeSource();
        var service = new BalanceService(source, new BalanceContributor(), Cfg(), () => T0);
        source.Raise(Snap());
        source.Raise(Snap());
        Assert.Equal(2, service.EvaluationCount); // exactly one evaluation per observed snapshot
        foreach (var type in typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Balance"))
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        }
        Assert.Equal(1500, TorrentObserverSizingBudget.ActivePollIntervalMs); // rides existing cadence (B6)
        Assert.Contains("numSeeders", new ObserverPollScheduler().NarrowKeys);
    }

    [Fact] public void AdaptivePeers_MasterOffUnregisteredAndRemoved()
    {
        var source = new FakeSource();
        var contributor = new BalanceContributor();
        var service = new BalanceService(source, contributor, Cfg(engageDwell: 0), () => T0);
        source.Raise(PoorSnap(active: 2));
        Assert.True(contributor.IsRegistered);
        Assert.NotNull(contributor.GetCurrentContribution());

        service.Config = Cfg(engageDwell: 0, master: false);
        source.Raise(PoorSnap(active: 2));
        Assert.False(contributor.IsRegistered);  // Registered and contribution value
        Assert.Null(contributor.GetCurrentContribution()); // are reported SEPARATELY
        Assert.Equal(BalanceLevel.Normal, service.LastResult!.Level);
    }

    [Fact] public void AdaptivePeers_InertWhenResolverFlagOff()
    {
        var prior = ResolverFeatureFlags.UseCapResolver;
        try
        {
            Assert.True(prior);
            ResolverFeatureFlags.UseCapResolver = false;
            var c = new BalanceContributor();
            c.SetRegistered(true);
            Assert.True(c.Publish(new Dictionary<string, long> { [BalanceEvaluator.OptionConcurrent] = 3 },
                T0, 15000));
            Assert.NotNull(c.GetCurrentContribution());
            // With the resolver off there is no apply path: the contribution is plain data.
            Assert.DoesNotContain("Apply", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Engine", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Rpc", typeof(CapContributor).GetMethods().Select(m => m.Name));
        }
        finally { ResolverFeatureFlags.UseCapResolver = prior; }
    }

    [Fact] public void AdaptivePeers_DisposeUnsubscribes()
    {
        var source = new FakeSource();
        var contributor = new BalanceContributor();
        var service = new BalanceService(source, contributor, Cfg());
        Assert.True(service.IsSubscribed);
        source.Raise(Snap());
        Assert.Equal(1, service.EvaluationCount);
        service.Dispose();
        Assert.False(service.IsSubscribed);
        source.Raise(PoorSnap(active: 2));
        Assert.Equal(1, service.EvaluationCount);
        Assert.False(contributor.IsRegistered);
        Assert.Null(contributor.GetCurrentContribution());
    }

    [Fact] public void AdaptivePeers_NoDirectEngineOrGateCalls()
    {
        var t = typeof(BalanceContributor);
        Assert.Equal(new[] { typeof(ICapContributorProvider) }, t.GetInterfaces());
        var balanceTypes = typeof(BalanceEvaluator).Assembly.GetTypes()
            .Where(x => x.Namespace == "Gannet.Core.Balance").ToArray();
        Assert.NotEmpty(balanceTypes);
        foreach (var type in balanceTypes)
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(m.Name,
                    @"\b(Gate|Rpc|Aria2|Apply|Send|Call|Invoke|Request|Delete)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase), m.Name);
            }
        }
        Assert.Equal("balance.f4", BalanceContributor.SourceIdValue);
    }

    // ---------- Defect 11 repro: runtime balance journaling ----------

    [Fact] public void RuntimeJournaling_AppendsAllJournalKinds_AndSkipsWhenEmpty()
    {
        var dbPath = Path.Combine(_dir, "runtime-journal.db");
        using var journal = new TorrentJournal(dbPath);
        var source = new FakeSource();
        var contributor = new BalanceContributor();
        var cfg = Cfg(engageDwell: 0);
        var service = new BalanceService(source, contributor, cfg, () => T0, journal: journal);

        // Empty AllJournalKinds (Healthy, Normal) -> no journal rows written.
        var r0 = service.OnObserverSnapshot(Snap(), cfg, T0);
        Assert.Empty(r0.AllJournalKinds);
        Assert.Equal(0, journal.Count());

        // Level change Normal -> Cautious produces balance.level_changed.
        var r1 = service.OnObserverSnapshot(PoorSnap(active: 2), cfg, T0.AddSeconds(1));
        Assert.Contains("balance.level_changed", r1.AllJournalKinds);
        var levelRows = journal.Query(kind: "balance.level_changed");
        var levelRow = Assert.Single(levelRows);
        Assert.True(BalanceJournalKinds.IsBalanceKind(levelRow.kind));
        Assert.Contains(BalanceEvaluator.OptionConcurrent, levelRow.evidence_json);

        // Steady Cautious (empty AllJournalKinds) -> no new journal rows.
        var countAfterLevel = journal.Count();
        var r2 = service.OnObserverSnapshot(PoorSnap(active: 2), cfg, T0.AddSeconds(2));
        Assert.Empty(r2.AllJournalKinds);
        Assert.Equal(countAfterLevel, journal.Count());

        // Missing narrow-key signals -> balance.signal_unknown (and idempotent on repeat).
        var r3 = service.OnObserverSnapshot(Snap(upload: null, download: null), cfg, T0.AddSeconds(3));
        Assert.Contains("balance.signal_unknown", r3.AllJournalKinds);
        var unknownRow = Assert.Single(journal.Query(kind: "balance.signal_unknown"));
        Assert.True(BalanceJournalKinds.IsBalanceKind(unknownRow.kind));
        Assert.Contains("uploadSpeed:unknown", unknownRow.evidence_json);

        service.OnObserverSnapshot(Snap(upload: null, download: null), cfg, T0.AddSeconds(4));
        Assert.Single(journal.Query(kind: "balance.signal_unknown"));

        // Signals restored -> balance.signal_restored.
        var r5 = service.OnObserverSnapshot(Snap(), cfg, T0.AddSeconds(5));
        Assert.Contains("balance.signal_restored", r5.AllJournalKinds);
        var restoredRow = Assert.Single(journal.Query(kind: "balance.signal_restored"));
        Assert.True(BalanceJournalKinds.IsBalanceKind(restoredRow.kind));

        // Stale core beyond StaleHoldMs -> balance.stale_release.
        var staleSnap = Snap(built: T0.AddSeconds(6), maxAge: TimeSpan.FromSeconds(1));
        var rHold = service.OnObserverSnapshot(staleSnap, cfg, T0.AddSeconds(8));
        Assert.Empty(rHold.AllJournalKinds);
        var rRelease = service.OnObserverSnapshot(staleSnap, cfg, T0.AddSeconds(70));
        Assert.Contains("balance.stale_release", rRelease.AllJournalKinds);
        var releaseRow = Assert.Single(journal.Query(kind: "balance.stale_release"));
        Assert.True(BalanceJournalKinds.IsBalanceKind(releaseRow.kind));

        foreach (var row in journal.Query())
            Assert.True(BalanceJournalKinds.IsBalanceKind(row.kind));
    }
}
