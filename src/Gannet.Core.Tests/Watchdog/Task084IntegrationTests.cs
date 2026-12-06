using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Watchdog;

namespace Gannet.Core.Tests.Watchdog;

// TASK 0.84 (F25, §5): the 24 FROZEN integration pins — exactly
// R-84-09..15, 19, 20, 22, 23, 24, 35..46 (7 + 5 + 12 = 24).
// The other 40 pins live in Task084WatchdogTests.cs.
public sealed class Task084IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task084IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "wd084-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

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
        DateTimeOffset? connectionsAsOf = null, DateTimeOffset? workingSetAsOf = null,
        long? availableDisk = null)
    {
        var b = built ?? T0;
        return ResourceSnapshotBuilder.Build(b, maxAge ?? ResourceSnapshotBuilder.DefaultMaxFactAge,
            connections, active, leechers, engine, workingSet,
            coreAsOf: b, connectionsAsOf: connectionsAsOf ?? b, workingSetAsOf: workingSetAsOf ?? b,
            peerReads: peers, availableDiskBytes: availableDisk);
    }

    private static WatchdogResult Eval(ResourceSnapshot s, WatchdogConfig c,
        WatchdogDwellState? state = null, DateTimeOffset? now = null)
        => BrakeEvaluator.Evaluate(s, c, state ?? WatchdogDwellState.Initial, now ?? T0);

    private static PeerMaxPeersRead Unset(string id = "t") => new(id, PeerMaxPeersState.UnsetDefaultDerived);
    private static PeerMaxPeersRead ReadFail(string id = "t") => new(id, PeerMaxPeersState.ReadFailure);
    private static PeerMaxPeersRead Read(string id, int value) => new(id, PeerMaxPeersState.ReadValue, value);

    private static bool IsInitOnlySetter(PropertyInfo p)
    {
        var setter = p.SetMethod;
        if (setter is null) return true;
        return setter.ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
    }

    private sealed class FakeSource : IResourceSnapshotSource
    {
        public event EventHandler<ResourceSnapshot>? SnapshotPublished;
        public void Raise(ResourceSnapshot s) => SnapshotPublished?.Invoke(this, s);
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

    [Fact] public void Watchdog_DiskReserve_IsAdvisoryNotBrake()
    {
        const long gib = 1024L * 1024 * 1024;
        var cfg = Cfg() with { DiskReserveBytes = 5 * gib };

        var low = Eval(Snap(connections: 100, availableDisk: 1 * gib), cfg);
        Assert.True(low.DiskPressure);
        Assert.Equal(BrakeLevel.Normal, low.Level);
        Assert.Empty(low.Contributions);
        Assert.StartsWith("disk_reserve_low:", low.Reason, StringComparison.Ordinal);
        Assert.Contains("watchdog.disk_pressure", low.AllJournalKinds);

        var healthy = Eval(Snap(connections: 100, availableDisk: 6 * gib), cfg);
        Assert.False(healthy.DiskPressure);
        Assert.Equal("pressure_clear", healthy.Reason);
        Assert.DoesNotContain("watchdog.disk_pressure", healthy.AllJournalKinds);
    }

    [Fact] public void Watchdog_FrozenCompositeWithProvenance()
    {
        var b = T0.AddSeconds(-1);
        var peers = new[] { Unset("a"), Read("b", 60) };
        var s = Snap(connections: 420, active: 3, leechers: 2, workingSet: 2048,
            built: b, peers: peers, connectionsAsOf: b.AddMilliseconds(-200),
            workingSetAsOf: b.AddMilliseconds(-500));
        Assert.Equal(b, s.BuiltAtUtc);
        Assert.Equal(ResourceSnapshotBuilder.DefaultMaxFactAge, s.MaxFactAge);
        Assert.Equal(b.AddMilliseconds(-200), s.AggregateConnections.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-500), s.WorkingSetBytes.AsOfUtc);
        Assert.Equal(2, s.PeerReads.Count);
        Assert.Equal(55 + 60, s.EffectivePeersSum.Value);
        var a = Eval(s, Cfg());
        var again = Eval(s, Cfg());
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(again));
    }

    [Fact] public void Watchdog_EvaluatorIsPureDeterministic()
    {
        var m = typeof(BrakeEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(4, ps.Length);
        Assert.Equal(typeof(ResourceSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(WatchdogConfig), ps[1].ParameterType);
        Assert.Equal(typeof(WatchdogDwellState), ps[2].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[3].ParameterType);

        var s = Snap(connections: 450);
        var cfg = Cfg();
        var before = JsonSerializer.Serialize(s);
        var r1 = Eval(s, cfg, WatchdogDwellState.Initial, T0);
        var r2 = Eval(s, cfg, WatchdogDwellState.Initial, T0);
        Assert.Equal(JsonSerializer.Serialize(r1), JsonSerializer.Serialize(r2));
        Assert.Equal(before, JsonSerializer.Serialize(s)); // no live read/mutation
    }

    [Fact] public void Watchdog_UnknownNeverHealthy()
    {
        // HONESTY CORE (R-84-11): an Unknown signal exerts NO pressure and can
        // never yield Healthy.
        var unknown = Eval(Snap(connections: null), Cfg());
        Assert.NotEqual(WatchdogStatus.Healthy, unknown.Status);
        Assert.Equal(WatchdogStatus.NotProtecting, unknown.Status);
        Assert.Equal(BrakeLevel.Normal, unknown.Level);
        Assert.Empty(unknown.Contributions); // no pressure from an unobservable signal

        // D-84-02: memory disabled => workingSetBytes not required. Healthy is
        // CORRECT here, and the scope explicitly lists only the connection ladder.
        var memoryDisabled = Eval(Snap(connections: 100, workingSet: null), Cfg());
        Assert.Equal(WatchdogStatus.Healthy, memoryDisabled.Status);
        Assert.Equal(new[] { "connection" }, memoryDisabled.CoverageScope.EnabledLadders);
        Assert.False(memoryDisabled.CoverageScope.Requires("workingSetBytes"));
    }

    [Fact] public void Watchdog_WorkingSetUnknownDegrades()
    {
        var cfg = Cfg(memoryBudget: 1024, memoryBrakeBytes: 512);
        var r = Eval(Snap(connections: 100, workingSet: null), cfg);
        Assert.Equal(WatchdogStatus.Degraded, r.Status);
        Assert.NotEqual(WatchdogStatus.Healthy, r.Status);
        Assert.Equal(BrakeLevel.Normal, r.Level); // Unknown => no pressure
        Assert.Empty(r.Contributions);
        Assert.Contains(r.UnknownSignals, x => x.StartsWith("workingSetBytes:", StringComparison.Ordinal));
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "required_signal_unavailable");
    }

    [Fact] public void Watchdog_AggregateConnectionsFromSnapshot()
    {
        var s = Snap(connections: 420); // sum comes from the snapshot, no RPC
        Assert.Equal(420, s.ObservedConnections);
        var r = Eval(s, Cfg(engageDwell: 0));
        Assert.Equal(420, r.ObservedConnections);
        Assert.Equal(BrakeLevel.Brake, r.Level);
        // The builder takes only values/provenance — no engine handle or RPC client.
        var ps = typeof(ResourceSnapshotBuilder).GetMethod("Build")!.GetParameters();
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact] public void Watchdog_StaleHoldThenRelease()
    {
        var cfg = Cfg(staleHold: 10000);
        var stale = Snap(connections: 450, built: T0, maxAge: TimeSpan.FromSeconds(1));
        var braked = new WatchdogDwellState(Level: BrakeLevel.Brake, ConnectionLevel: BrakeLevel.Brake,
            ConnBrakeSince: T0);
        var hold = Eval(stale, cfg, braked, T0.AddSeconds(2));
        Assert.True(stale.IsCoreStale(T0.AddSeconds(2)));
        Assert.Equal("stale_hold", hold.Reason);
        Assert.Equal(BrakeLevel.Brake, hold.Level); // held, not silently released
        Assert.True(hold.HasContribution(BrakeEvaluator.OptionConcurrent));

        var release = Eval(stale, cfg, hold.NextState, T0.AddSeconds(12));
        Assert.Equal("stale_release", release.Reason);
        Assert.Equal(BrakeLevel.Normal, release.Level);
        Assert.Empty(release.Contributions);
        Assert.Equal("watchdog.stale_release", release.JournalEventKind);
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "snapshots_stale");
    }

    [Fact] public void Watchdog_EngineDownIdleNoContribution()
    {
        var r = Eval(Snap(connections: 900, engine: TriBool.False), Cfg(engageDwell: 0));
        Assert.Equal(WatchdogStatus.Idle, r.Status);
        Assert.Equal(BrakeLevel.Normal, r.Level);
        Assert.Empty(r.Contributions);
        Assert.Equal("engine_idle", r.Reason);
    }

    // ---------- 5.3 Budget model (integration set) ----------

    [Fact] public void Watchdog_UnsetPeerDefaultVsReadFailureUnknown()
    {
        var unset = Unset("unset-torrent");
        Assert.True(unset.IsDefaultDerived);
        Assert.Equal(55, unset.EffectiveValue);
        Assert.Equal(WatchdogBudgetFacts.DefaultBtMaxPeers, unset.EffectiveValue);

        var failed = ReadFail("broken-torrent");
        Assert.True(failed.IsReadFailure);
        Assert.Null(failed.EffectiveValue); // read failure => Unknown, NOT 55 and NOT zero

        var read = Read("live", 42);
        Assert.Equal(42, read.EffectiveValue);
        Assert.False(read.IsDefaultDerived);

        var sUnset = Snap(peers: new[] { unset, read });
        Assert.Equal(SignalHealth.Available, sUnset.EffectivePeersSum.Health);
        Assert.Equal(55 + 42, sUnset.EffectivePeersSum.Value);
        var sFail = Snap(peers: new[] { unset, failed });
        Assert.Equal(SignalHealth.Unknown, sFail.EffectivePeersSum.Health);
    }

    [Fact] public void Watchdog_OverSubscriptionAdvisoryOnly()
    {
        var peers = Enumerable.Range(0, 10).Select(i => Unset("t" + i)).ToArray(); // 550 > 400
        var r = Eval(Snap(connections: 100, peers: peers), Cfg());
        Assert.True(r.OverSubscriptionAdvisory);
        Assert.Equal(BrakeLevel.Normal, r.Level);
        Assert.Empty(r.Contributions); // advisory only, no brake
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "peer_budget_over_subscribed");
    }

    [Fact] public void Watchdog_PressureUsesObservedNotNominal()
    {
        var peers = Enumerable.Range(0, 10).Select(i => Unset("t" + i)).ToArray(); // nominal 550
        var cfg = Cfg(engageDwell: 0);
        var low = Eval(Snap(connections: 100, peers: peers), cfg);
        Assert.Equal(BrakeLevel.Normal, low.Level); // nominal oversubscription alone is not pressure
        var high = Eval(Snap(connections: 450, peers: peers), cfg);
        Assert.Equal(BrakeLevel.Brake, high.Level); // observed aggregateConnections drives pressure
        Assert.Equal(450, high.ObservedConnections);
    }

    [Fact] public void Watchdog_InvalidBudgetNoBrakeDoctor()
    {
        var bad = Cfg(budget: 0);
        Assert.False(bad.IsValid);
        var r = Eval(Snap(connections: 900), bad);
        Assert.Equal(BrakeLevel.Normal, r.Level);
        Assert.Empty(r.Contributions);
        Assert.Equal("invalid_config", r.Reason);
        Assert.Equal(WatchdogStatus.NotProtecting, r.Status); // never "unlimited protection"
        Assert.Contains(WatchdogDoctor.Cases, c => c.Id == "invalid_config_store");
    }

    [Fact] public void Watchdog_PeerValuesReadOnly()
    {
        foreach (var p in typeof(PeerMaxPeersRead).GetProperties())
            Assert.True(IsInitOnlySetter(p)); // no per-torrent write surface
        foreach (var type in typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog"))
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var forbidden in new[] { "SetOption", "ChangeOption", "WriteOption", "BtMaxPeers", "Restart" })
                    Assert.DoesNotContain(forbidden, m.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
        var s = Snap(peers: new[] { Unset("a"), Read("b", 55) });
        Assert.Equal(2, s.PeerReads.Count); // read-only observation
    }

    // ---------- 5.5 Lever selection & SOFT semantics (integration set) ----------

    [Fact] public void Watchdog_ConnectionPressureNeverBrakesSpeed()
    {
        // Both pressures present: connection pressure MUST win and speed caps MUST
        // be suppressed (§2.5 / B3: throttling below bt-request-peer-speed-limit
        // would increase peer growth).
        var cfg = Cfg(engageDwell: 0, emergencyDwell: 0,
            memoryBudget: 1000, memoryBrakeBytes: 512, memoryEmergencyBytes: 256);
        var r = Eval(Snap(connections: 450, workingSet: 1100), cfg);
        Assert.True(r.ConnectionPressure);
        Assert.Equal(BrakeLevel.Brake, r.Level);
        Assert.True(r.HasContribution(BrakeEvaluator.OptionConcurrent));
        Assert.Equal(2, r.Contributions[BrakeEvaluator.OptionConcurrent]);
        Assert.False(r.HasContribution(BrakeEvaluator.OptionDownload));
        Assert.False(r.HasContribution(BrakeEvaluator.OptionUpload));

        // D-84-04: the -j value must reach EFFECTIVE through the REAL CapResolver,
        // not merely appear in evaluator output.
        var contributor = new WatchdogContributor();
        contributor.SetRegistered(true);
        var resolver = new CapResolver();
        resolver.Register(contributor);
        Assert.True(contributor.Publish(r.Contributions, T0, cfg.ContributionExpiryMs));
        var effective = resolver.GetEffectiveCaps(T0);
        Assert.Equal(2, effective.MaxConcurrentDownloads.Value);
        Assert.Contains("watchdog.f25", effective.MaxConcurrentDownloads.BindingSources);
        Assert.Equal(0, effective.MaxOverallDownloadLimit.Value);
        Assert.DoesNotContain("watchdog.f25", effective.MaxOverallDownloadLimit.BindingSources);
        Assert.DoesNotContain("watchdog.f25", effective.MaxOverallUploadLimit.BindingSources);
    }

    [Fact] public void Watchdog_MemoryLeversSuppressedOnConnectionPressure()
    {
        // Logic-only pin: the memory ladder is unreachable in production because
        // B7 found no working-set provider and MemoryBudgetBytes defaults to 0 (D-84-02).
        var cfg = Cfg(engageDwell: 0, emergencyDwell: 0,
            memoryBudget: 1000, memoryBrakeBytes: 512, memoryEmergencyBytes: 256);
        var memoryOnly = Eval(Snap(connections: 100, workingSet: 1100), cfg);
        Assert.True(memoryOnly.MemoryPressure);
        Assert.False(memoryOnly.ConnectionPressure);
        Assert.Equal(512, memoryOnly.Contributions[BrakeEvaluator.OptionDownload]);
        Assert.False(memoryOnly.HasContribution(BrakeEvaluator.OptionConcurrent));

        var both = Eval(Snap(connections: 450, workingSet: 1600), cfg);
        Assert.True(both.ConnectionPressure);
        Assert.False(both.HasContribution(BrakeEvaluator.OptionDownload)); // suppressed
        Assert.True(both.HasContribution(BrakeEvaluator.OptionConcurrent));
    }

    [Fact] public void Watchdog_RegistersAsSoftContributor()
    {
        var c = new WatchdogContributor();
        Assert.Equal("watchdog.f25", c.SourceId);
        Assert.Equal("watchdog.f25", WatchdogContributor.SourceIdValue);
        Assert.Equal(ContributorPriorityClass.SOFT, c.PriorityClass);
        Assert.False(c.IsRegistered);
        Assert.Null(c.GetCurrentContribution());
        c.SetRegistered(true);
        Assert.True(c.IsRegistered); // Registered reported separately from contribution value
        Assert.Null(c.GetCurrentContribution());
    }

    [Fact] public void Watchdog_NormalNoContribution()
    {
        var source = new FakeSource();
        var c = new WatchdogContributor();
        var service = new WatchdogService(source, c, Cfg(), () => T0);
        source.Raise(Snap(connections: 100));
        Assert.Equal(BrakeLevel.Normal, service.LastResult!.Level);
        Assert.Empty(service.LastResult.Contributions);
        Assert.Null(c.GetCurrentContribution()); // 0 / omit = no contribution
        Assert.False(c.Publish(new Dictionary<string, long>(), T0, 15000));
    }

    [Fact] public void Watchdog_EmitsRawBytesNoSuffix()
    {
        var c = new WatchdogContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long>
        {
            [BrakeEvaluator.OptionDownload] = 1048576,
            [BrakeEvaluator.OptionUpload] = 262144,
            [BrakeEvaluator.OptionConcurrent] = 8
        }, T0, 15000, reason: "watchdog"));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(1048576L, contribution.MaxOverallDownloadLimit);
        Assert.Equal(262144L, contribution.MaxOverallUploadLimit);
        Assert.Equal(8, contribution.MaxConcurrentDownloads);
        Assert.IsType<long>(contribution.MaxOverallDownloadLimit);
        Assert.IsType<int>(contribution.MaxConcurrentDownloads);
        foreach (var suffix in new[] { "KiB", "MiB", "GiB", "KB", "MB", "GB", "bps", "B/s", "bytes" })
            Assert.DoesNotContain(suffix, contribution.ReasonString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void Watchdog_SoftNeverRaises()
    {
        var resolver = new CapResolver();
        var hard = new HardProvider("hard.user", new CapContributor("hard.user",
            ContributorPriorityClass.HARD, MaxOverallDownloadLimit: 100, MaxOverallUploadLimit: 0,
            MaxConcurrentDownloads: 1, Timestamp: T0));
        resolver.Register(hard);
        var watchdog = new WatchdogContributor();
        watchdog.SetRegistered(true);
        resolver.Register(watchdog);
        Assert.True(watchdog.Publish(new Dictionary<string, long>
        {
            [BrakeEvaluator.OptionDownload] = 1000,
            [BrakeEvaluator.OptionConcurrent] = 2
        }, T0, 15000));
        var effective = resolver.GetEffectiveCaps(T0);
        Assert.Equal(100, effective.MaxOverallDownloadLimit.Value); // SOFT 1000 cannot raise above HARD 100
        Assert.Equal(1, effective.MaxConcurrentDownloads.Value);     // SOFT 2 cannot raise above HARD 1
    }

    [Fact] public void Watchdog_EmitsChangeOnlyOnValueChange()
    {
        var c = new WatchdogContributor();
        c.SetRegistered(true);
        var events = 0;
        CapContributor? last = null;
        c.ContributionChanged += (_, e) => { events++; last = e; };

        var v1 = new Dictionary<string, long> { [BrakeEvaluator.OptionConcurrent] = 2 };
        Assert.True(c.Publish(v1, T0, 15000));
        Assert.Equal(1, events);
        Assert.NotNull(last);
        Assert.False(c.Publish(new Dictionary<string, long>(v1), T0.AddSeconds(1), 15000));
        Assert.Equal(1, events); // same values / new timestamp is not a change
        Assert.True(c.Publish(new Dictionary<string, long> { [BrakeEvaluator.OptionConcurrent] = 1 }, T0, 15000));
        Assert.Equal(2, events);
        Assert.Equal(1, last!.MaxConcurrentDownloads);
    }

    [Fact] public void Watchdog_ActiveWithdrawalNotExpiryDependent()
    {
        var c = new WatchdogContributor();
        c.SetRegistered(true);
        var events = new List<CapContributor?>();
        c.ContributionChanged += (_, e) => events.Add(e);
        Assert.True(c.Publish(new Dictionary<string, long> { [BrakeEvaluator.OptionConcurrent] = 2 },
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

    [Fact] public void Watchdog_ProductionCompositionRootWired()
    {
        // Core-side composition root: the watchdog is instantiated once, SUBSCRIBES
        // to the snapshot source, evaluates and publishes to C1. The shipped-app
        // host binding (B13 / DP-09) is a Shell concern outside this Core slice.
        var source = new FakeSource();
        var contributor = new WatchdogContributor();
        var resolver = new CapResolver();
        var service = new WatchdogService(source, contributor, Cfg(engageDwell: 0), () => T0, resolver);
        Assert.True(service.IsSubscribed);
        source.Raise(Snap(connections: 450));
        Assert.Equal(1, service.EvaluationCount);
        Assert.NotNull(service.LastResult);
        Assert.Equal("watchdog.f25", contributor.SourceId);
        Assert.True(contributor.IsRegistered);
        Assert.NotNull(contributor.GetCurrentContribution());
        Assert.Equal(2, contributor.GetCurrentContribution()!.MaxConcurrentDownloads);
    }

    [Fact] public void Watchdog_RidesObserverCadenceNoNewLoop()
    {
        var source = new FakeSource();
        var service = new WatchdogService(source, new WatchdogContributor(), Cfg(), () => T0);
        source.Raise(Snap(connections: 100));
        source.Raise(Snap(connections: 100));
        Assert.Equal(2, service.EvaluationCount); // exactly one evaluation per observed snapshot
        foreach (var type in typeof(BrakeEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Watchdog"))
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        }
        Assert.Equal(1500, TorrentObserverSizingBudget.ActivePollIntervalMs); // rides existing cadence (B6)
    }

    [Fact] public void Watchdog_MasterOffUnregisteredAndRemoved()
    {
        var source = new FakeSource();
        var contributor = new WatchdogContributor();
        var service = new WatchdogService(source, contributor, Cfg(engageDwell: 0), () => T0);
        source.Raise(Snap(connections: 450));
        Assert.True(contributor.IsRegistered);
        Assert.NotNull(contributor.GetCurrentContribution());

        service.Config = Cfg(engageDwell: 0, master: false);
        source.Raise(Snap(connections: 450));
        Assert.False(contributor.IsRegistered);  // Registered and contribution value
        Assert.Null(contributor.GetCurrentContribution()); // are reported SEPARATELY
        Assert.Equal(BrakeLevel.Normal, service.LastResult!.Level);
    }

    [Fact] public void Watchdog_InertWhenResolverFlagOff()
    {
        var prior = ResolverFeatureFlags.UseCapResolver;
        try
        {
            Assert.True(prior);
            ResolverFeatureFlags.UseCapResolver = false;
            var c = new WatchdogContributor();
            c.SetRegistered(true);
            Assert.True(c.Publish(new Dictionary<string, long> { [BrakeEvaluator.OptionConcurrent] = 2 },
                T0, 15000));
            Assert.NotNull(c.GetCurrentContribution());
            // With the resolver off there is no apply path: the contribution is plain data.
            Assert.DoesNotContain("Apply", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Engine", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Rpc", typeof(CapContributor).GetMethods().Select(m => m.Name));
        }
        finally { ResolverFeatureFlags.UseCapResolver = prior; }
    }
}
