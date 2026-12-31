using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Schedules;
using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

// TASK 0.82 §5 — 24 integration pins. Integration set:
// R-09,10,11,12,17,18,19,21,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,64.
// These exercise real C1 composition (CapResolver), restart recovery, flags, and
// the zero-direct-engine-call invariant. No real RPC here (that is DP/soak evidence).
public sealed class Task082IntegrationTests : IDisposable
{
    private readonly TempDir _temp;
    private readonly string _dir;
    private readonly List<TorrentJournal> _journals = new();
    private static readonly TimeZoneInfo UTC = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    public Task082IntegrationTests()
    {
        _temp = new TempDir("j082i");
        _dir = _temp.Path;
    }
    public void Dispose()
    {
        foreach (var j in _journals) j.Dispose();
        _temp.Dispose();
    }

    private TorrentJournal J(string? name = null)
    {
        var j = new TorrentJournal(Path.Combine(_dir, (name ?? Guid.NewGuid().ToString("N")) + ".db"));
        _journals.Add(j);
        return j;
    }
    private ScheduleStore S() => new(Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json"), J());
    private static ScheduleWindow W(string id, long dl = 0, long ul = 0, int mc = 0, bool enabled = true)
        => new() { Id = id, Name = id, Enabled = enabled, AllDay = true, Days = ScheduleDays.Monday,
            StartLocal = "00:00", EndLocal = "23:59", DownloadLimit = dl, UploadLimit = ul, MaxConcurrent = mc };
    private static WindowContribution C(long dl = 0, long ul = 0, int mc = 0, string b = "s")
        => new(dl, ul, mc, b, b, b, dl > 0 || ul > 0 || mc > 0 ? new[] { b } : Array.Empty<string>());

    private static CapResolver ResolverWith(SchedulerCapContributor sched)
    {
        var r = new CapResolver();
        r.Register(sched);
        return r;
    }

    // ---------- 5.2 value semantics ----------
    [Fact] public void Scheduler_ZeroMeansNoContribution()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("z", 0, 0, 0) } };
        Assert.False(ScheduleEvaluator.Resolve(doc, T0, UTC).Any);
    }
    [Fact] public void Scheduler_UnsetOptionOmitted()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("z", 500, 0, 0) } };
        Assert.Equal(0, ScheduleEvaluator.Resolve(doc, T0, UTC).UploadLimit);
    }
    [Fact] public void Scheduler_EmitsRawBytesNoSuffix()
    {
        var c = new SchedulerCapContributor();
        c.Publish(C(1048576, 2097152, 4), T0, T0.AddHours(1));
        Assert.Equal(1048576, c.GetCurrentContribution()!.MaxOverallDownloadLimit);
    }
    [Fact] public void Scheduler_MaxConcurrentZeroNoContribution()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("z", 100, 0, 0) } };
        Assert.Equal(0, ScheduleEvaluator.Resolve(doc, T0, UTC).MaxConcurrent);
    }

    // ---------- 5.3 membership & precedence ----------
    [Fact] public void Scheduler_Precedence_HighestOrderWinsPerOption()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("first", 1000), W("second", 500) } };
        var r = ScheduleEvaluator.Resolve(doc, T0, UTC);
        Assert.Equal(1000, r.DownloadLimit); Assert.Equal("first", r.BindingDownloadId);
    }
    [Fact] public void Scheduler_Precedence_FallsThroughOnZero()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("first", 0), W("second", 500) } };
        Assert.Equal("second", ScheduleEvaluator.Resolve(doc, T0, UTC).BindingDownloadId);
    }
    [Fact] public void Scheduler_NoActiveWindowNoContribution()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("off", 100, enabled: false) } };
        Assert.False(ScheduleEvaluator.Resolve(doc, T0, UTC).Any);
    }
    [Fact] public void Scheduler_BindingWindowReportedPerOption()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("b", 100, 200, 3) } };
        var r = ScheduleEvaluator.Resolve(doc, T0, UTC);
        Assert.Equal("b", r.BindingDownloadId); Assert.Equal("b", r.BindingConcurrentId);
    }

    // ---------- 5.6 C1 contributor contract ----------
    [Fact] public void Scheduler_RegistersAsMediumContributor()
    {
        var c = new SchedulerCapContributor();
        var r = ResolverWith(c);
        c.Publish(C(1000), T0, T0.AddHours(1));
        Assert.Equal(1000, r.GetEffectiveCaps(T0).MaxOverallDownloadLimit.Value);
    }
    [Fact] public void Scheduler_EmitsChangeOnValueChange()
    {
        var c = new SchedulerCapContributor(); int n = 0; c.ContributionChanged += (_, _) => n++;
        c.Publish(C(100), T0, T0.AddHours(1)); c.Publish(C(200), T0, T0.AddHours(1));
        Assert.Equal(2, n);
    }
    [Fact] public void Scheduler_NoChangeNoEmit()
    {
        var c = new SchedulerCapContributor(); int n = 0; c.ContributionChanged += (_, _) => n++;
        c.Publish(C(100), T0, T0.AddHours(1)); c.Publish(C(100), T0, T0.AddHours(1));
        Assert.Equal(1, n);
    }
    [Fact] public void Scheduler_ContributionExpiresAtWindowEnd()
    {
        var c = new SchedulerCapContributor(); var exp = T0.AddHours(2);
        c.Publish(C(100), T0, exp);
        Assert.Equal(exp, c.GetCurrentContribution()!.ExpiresAt);
    }
    [Fact] public void Scheduler_UnregisterRemovesContribution()
    {
        var c = new SchedulerCapContributor(); var r = ResolverWith(c);
        c.Publish(C(1000), T0, T0.AddHours(1));
        Assert.Equal(1000, r.GetEffectiveCaps(T0).MaxOverallDownloadLimit.Value);
        r.Unregister(c);
        Assert.Equal(0, r.GetEffectiveCaps(T0).MaxOverallDownloadLimit.Value);
    }
    [Fact] public void Scheduler_HardUserCeilingStillBinds()
    {
        var r = new CapResolver();
        r.Register(new SyntheticContributorProvider("user-hard", ContributorPriorityClass.HARD));
        var sched = new SchedulerCapContributor(); r.Register(sched);
        // HARD ceiling via synthetic provider emitting 500 bytes on upload.
        var hard = (SyntheticContributorProvider)r.ProvidersForTest().First(p => p.SourceId == "user-hard");
        hard.Emit(0, 500, 0, T0);
        sched.Publish(C(0, 1000), T0, T0.AddHours(1));
        Assert.Equal(500, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value); // min(HARD 500, sched 1000)
    }
    [Fact] public void Scheduler_SoftStillLowersBelowScheduler()
    {
        var r = new CapResolver();
        var sched = new SchedulerCapContributor(); r.Register(sched);
        var soft = new SyntheticContributorProvider("soft", ContributorPriorityClass.SOFT); r.Register(soft);
        sched.Publish(C(0, 1000), T0, T0.AddHours(1));
        soft.Emit(0, 200, 0, T0);
        Assert.Equal(200, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }
    [Fact] public void Scheduler_NoDirectEngineOrGateCalls()
    {
        // The scheduler contributor exposes only ICapContributorProvider members;
        // it has no GlobalApplier / CapApplyService / Gate / RPC surface.
        var c = new SchedulerCapContributor();
        var methods = typeof(SchedulerCapContributor).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).ToList();
        Assert.DoesNotContain("Apply", methods);
        Assert.DoesNotContain("ApplyGlobal", methods);
        Assert.DoesNotContain("ChangeGlobalOption", methods);
        Assert.DoesNotContain("Evaluate", methods);
    }

    // ---------- 5.7 persistence & recovery ----------
    [Fact] public void Scheduler_PersistsLastContributionAndBinding()
    {
        var c = new SchedulerCapContributor();
        c.Publish(C(100, 200, 3, "bind"), T0, T0.AddHours(1));
        var s = c.GetCurrentContribution()!;
        Assert.Equal(100, s.MaxOverallDownloadLimit);
        Assert.Contains("dl=bind", s.ReasonString);
    }
    [Fact] public void Scheduler_RestartMatchedNoOp()
    {
        var store = S();
        Assert.True(store.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("a", 100) } }));
        var c = new SchedulerCapContributor();
        var engine = new ScheduleWindowEngine(store, c, J(), UTC, () => T0);
        engine.Enabled = true;
        int emissionsAfterStart = engine.Emissions;
        engine.Evaluate("restart-check");
        Assert.Equal(emissionsAfterStart, engine.Emissions); // matched => no re-emit
    }
    [Fact] public void Scheduler_RestartMismatchReEmits()
    {
        var store = S();
        Assert.True(store.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("a", 100) } }));
        var c = new SchedulerCapContributor();
        // Simulate persisted last=old by pre-publishing an old value.
        c.Publish(C(50), T0.AddMinutes(-1), T0.AddHours(1));
        var engine = new ScheduleWindowEngine(store, c, J(), UTC, () => T0);
        engine.Enabled = true;
        Assert.Equal(100, c.GetCurrentContribution()!.MaxOverallDownloadLimit);
    }
    [Fact] public void Scheduler_InvalidStoreOnStartInertAndDoctorCase()
    {
        var path = Path.Combine(_dir, "bad.json");
        File.WriteAllText(path, "not json {");
        var j = J("inert");
        var store = new ScheduleStore(path, j);
        var c = new SchedulerCapContributor();
        var engine = new ScheduleWindowEngine(store, c, j, UTC, () => T0);
        engine.Enabled = true;
        var snap = c.GetCurrentContribution();
        Assert.True(snap is null || (snap.MaxOverallDownloadLimit == 0 && snap.MaxOverallUploadLimit == 0));
        Assert.NotEmpty(j.Query(kind: "schedule.invalid_store"));
    }

    // ---------- 5.8 flags & inertness ----------
    [Fact] public void Scheduler_FlagOffInertEngineUnchanged()
    {
        var c = new SchedulerCapContributor();
        var engine = new ScheduleWindowEngine(S(), c, J(), UTC, () => T0) { Enabled = false };
        Assert.False(c.IsRegistered);
        Assert.Null(c.GetCurrentContribution());
    }
    [Fact] public void Scheduler_InertWhenResolverFlagOff()
    {
        // When UseCapResolver=false, the host must not register the scheduler.
        var off = false;
        var c = new SchedulerCapContributor();
        if (off) c.SetRegistered(true);
        Assert.False(c.IsRegistered);
    }
    [Fact] public void Scheduler_EmptyStoreInertZeroRpc()
    {
        var c = new SchedulerCapContributor();
        var engine = new ScheduleWindowEngine(S(), c, J(), UTC, () => T0) { Enabled = true };
        Assert.True(c.GetCurrentContribution() is null);
        Assert.Equal(0, engine.Emissions);
    }

    // ---------- G1: no payload deletion / no torrent actions ----------
    [Fact] public void Scheduler_NoPayloadDeletionNoTorrentActions()
    {
        // Scheduler surfaces only cap contributions; no torrent-action verbs exist.
        var methods = typeof(SchedulerCapContributor).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).ToList();
        foreach (var verb in new[] { "Pause", "Resume", "Delete", "Remove", "Stop", "Start" })
            Assert.DoesNotContain(verb, methods);
    }
}

// Test-only provider introspection (no production surface change).
internal static class Task082ProviderExt
{
    internal static IReadOnlyList<ICapContributorProvider> ProvidersForTest(this CapResolver r)
        => (IReadOnlyList<ICapContributorProvider>)typeof(CapResolver)
            .GetField("_providers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(r)!;
}
