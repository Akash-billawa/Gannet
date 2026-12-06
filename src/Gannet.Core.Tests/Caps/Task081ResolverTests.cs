using System;
using System.IO;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Xunit;

namespace Gannet.Core.Tests.Caps;

// TASK 0.81 §5 — semantics / resolver algorithm / debounce pins.
public sealed class Task081ResolverTests : IDisposable
{
    private readonly string _dir;
    public Task081ResolverTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j081-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private static SyntheticContributorProvider P(string id, ContributorPriorityClass c,
        long dl = 0, long ul = 0, int j = 0, DateTimeOffset? ts = null, DateTimeOffset? exp = null)
    {
        var p = new SyntheticContributorProvider(id, c);
        p.Emit(dl, ul, j, ts ?? T0, exp);
        return p;
    }

    // ---------- Semantics ----------
    [Fact] public void Semantics_ZeroDistinction_HardIsNoCeiling()
        => Assert.True(ContributionSemantics.HardZeroMeansUnrestricted(false));

    [Fact] public void Semantics_ZeroDistinction_MediumIsNoContribution()
        => Assert.False(ContributionSemantics.Contributes(ContributorPriorityClass.MEDIUM, 0, false));

    [Fact] public void Semantics_ZeroDistinction_SoftIsNoContribution()
        => Assert.False(ContributionSemantics.Contributes(ContributorPriorityClass.SOFT, 0, false));

    [Fact] public void Semantics_ZeroDistinction_MaxConcurrentIsNoContribution()
        => Assert.False(ContributionSemantics.Contributes(ContributorPriorityClass.MEDIUM, 0, true));

    [Fact] public void Semantics_NegativeValueRejected()
        => Assert.True(ContributionSemantics.RejectNegative(-1));

    // ---------- Upload/download algorithm ----------
    [Fact] public void Resolver_NoContributorsEffectiveUnrestricted()
    {
        var r = new CapResolver();
        Assert.Equal(0, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_OnlyMediumMin()
    {
        var r = new CapResolver();
        r.Register(P("m1", ContributorPriorityClass.MEDIUM, ul: 2_000_000));
        r.Register(P("m2", ContributorPriorityClass.MEDIUM, ul: 1_000_000));
        Assert.Equal(1_000_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_OnlySoftMin()
    {
        var r = new CapResolver();
        r.Register(P("s1", ContributorPriorityClass.SOFT, ul: 1_500_000));
        Assert.Equal(1_500_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_BothMediumAndSoftMin()
    {
        var r = new CapResolver();
        r.Register(P("m", ContributorPriorityClass.MEDIUM, ul: 2_000_000));
        r.Register(P("s", ContributorPriorityClass.SOFT, ul: 1_000_000));
        Assert.Equal(1_000_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_HardCeilingAppliesBelowCombined()
    {
        var r = new CapResolver();
        r.Register(P("u", ContributorPriorityClass.HARD, ul: 500_000));
        r.Register(P("m", ContributorPriorityClass.MEDIUM, ul: 2_000_000));
        Assert.Equal(500_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_HardCeilingDoesNotRaiseAboveCombined()
    {
        var r = new CapResolver();
        r.Register(P("u", ContributorPriorityClass.HARD, ul: 2_000_000));
        r.Register(P("m", ContributorPriorityClass.MEDIUM, ul: 500_000));
        Assert.Equal(500_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_SoftCannotRaiseAboveMedium()
    {
        var r = new CapResolver();
        r.Register(P("m", ContributorPriorityClass.MEDIUM, ul: 500_000));
        r.Register(P("s", ContributorPriorityClass.SOFT, ul: 2_000_000));
        Assert.Equal(500_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_SoftLowerThanMediumBinds()
    {
        var r = new CapResolver();
        r.Register(P("m", ContributorPriorityClass.MEDIUM, ul: 2_000_000));
        r.Register(P("s", ContributorPriorityClass.SOFT, ul: 250_000));
        Assert.Equal(250_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_BindingContributorSelectedHighestPriorityOnTie()
    {
        var r = new CapResolver();
        r.Register(P("hard", ContributorPriorityClass.HARD, ul: 1_000_000, ts: T0.AddMinutes(5)));
        r.Register(P("medium", ContributorPriorityClass.MEDIUM, ul: 1_000_000, ts: T0));
        var effective = r.GetEffectiveCaps(T0);
        Assert.Equal("hard", effective.MaxOverallUploadLimit.BindingSource);
        Assert.Contains("hard", effective.MaxOverallUploadLimit.BindingSources);
        Assert.Contains("medium", effective.MaxOverallUploadLimit.BindingSources); // ties shown
    }

    [Fact] public void Resolver_TieShowsAllContributorsAtBindingValue()
    {
        var r = new CapResolver();
        r.Register(P("m1", ContributorPriorityClass.MEDIUM, ul: 1_000_000, ts: T0));
        r.Register(P("m2", ContributorPriorityClass.MEDIUM, ul: 1_000_000, ts: T0.AddMinutes(1)));
        var effective = r.GetEffectiveCaps(T0);
        Assert.Equal(2, effective.MaxOverallUploadLimit.BindingSources.Length);
    }

    [Fact] public void Resolver_ExpiredContributorExcluded()
    {
        var r = new CapResolver();
        r.Register(P("expired", ContributorPriorityClass.MEDIUM, ul: 100_000, exp: T0.AddSeconds(-1)));
        r.Register(P("live", ContributorPriorityClass.MEDIUM, ul: 900_000));
        Assert.Equal(900_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Resolver_UnregisteredContributorExcluded()
    {
        var r = new CapResolver();
        var p = P("gone", ContributorPriorityClass.MEDIUM, ul: 100_000);
        r.Register(p);
        Assert.Equal(100_000, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
        r.Unregister(p);
        Assert.Equal(0, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    // ---------- max-concurrent algorithm ----------
    [Fact] public void ResolverMaxConcurrent_NoContributorsReturnsDefault()
        => Assert.Equal(5, new CapResolver(defaultMaxConcurrent: 5).GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);

    [Fact] public void ResolverMaxConcurrent_HardCeiling()
    {
        var r = new CapResolver();
        r.Register(P("u", ContributorPriorityClass.HARD, j: 3));
        Assert.Equal(3, r.GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);
    }

    [Fact] public void ResolverMaxConcurrent_LatencyIgnoredJournalsSkipped()
    {
        using var j = new TorrentJournal(Path.Combine(_dir, "j.db"));
        var r = new CapResolver(j);
        r.Register(P("latency", ContributorPriorityClass.SOFT, ul: 100_000, j: 1));
        r.Register(P("m", ContributorPriorityClass.MEDIUM, j: 4));
        Assert.Equal(4, r.GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);
        Assert.NotEmpty(j.Query(kind: "caps.ignored_contributor"));
    }

    [Fact] public void ResolverMaxConcurrent_WatchdogLowers()
    {
        var r = new CapResolver();
        r.Register(P("m", ContributorPriorityClass.MEDIUM, j: 8));
        r.Register(P("watchdog", ContributorPriorityClass.SOFT, j: 2));
        Assert.Equal(2, r.GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);
    }

    [Fact] public void ResolverMaxConcurrent_FloorAtOne()
    {
        var r = new CapResolver();
        r.Register(P("bad", ContributorPriorityClass.MEDIUM, j: -5));
        Assert.Equal(1, r.GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);
    }

    [Fact] public void ResolverMaxConcurrent_WatchdogAndSchedulerCompose()
    {
        var r = new CapResolver();
        r.Register(P("scheduler", ContributorPriorityClass.MEDIUM, j: 6));
        r.Register(P("watchdog", ContributorPriorityClass.SOFT, j: 3));
        Assert.Equal(3, r.GetEffectiveCaps(T0).MaxConcurrentDownloads.Value);
    }

    // ---------- debounce ----------
    [Fact] public void Debounce_HardImmediateNoStabilityWindow()
    {
        var d = new Debouncer();
        Assert.True(d.ShouldEmitImmediate("uplimit", 1000));
    }

    [Fact] public void Debounce_MediumHeldFiveSeconds()
    {
        var now = T0;
        var d = new Debouncer(() => now);
        Assert.False(d.ShouldEmitAfterStability("uplimit", 1000));
        now = now.AddSeconds(4);
        Assert.False(d.ShouldEmitAfterStability("uplimit", 1000));
        now = now.AddSeconds(2);
        Assert.True(d.ShouldEmitAfterStability("uplimit", 1000));
    }

    [Fact] public void Debounce_SoftHeldFiveSeconds()
    {
        var now = T0;
        var d = new Debouncer(() => now);
        Assert.False(d.ShouldEmitAfterStability("uplimit", 500));
        now = now.AddSeconds(6);
        Assert.True(d.ShouldEmitAfterStability("uplimit", 500));
    }

    [Fact] public void Debounce_ResetOnNewCandidateWithinWindow()
    {
        var now = T0;
        var d = new Debouncer(() => now);
        d.ShouldEmitAfterStability("uplimit", 1000);
        now = now.AddSeconds(4);
        d.ShouldEmitAfterStability("uplimit", 2000); // resets
        now = now.AddSeconds(6); // 6 s after the reset, past the 5 s window
        Assert.True(d.ShouldEmitAfterStability("uplimit", 2000));
        now = now.AddSeconds(10);
        Assert.False(d.ShouldEmitAfterStability("uplimit", 2000));
    }

    [Fact] public void Debounce_NoEmitWhenEffectiveUnchanged()
    {
        var d = new Debouncer();
        d.MarkApplied("uplimit", 1000);
        Assert.False(d.ShouldEmitAfterStability("uplimit", 1000));
    }

    [Fact] public void Debounce_PerOptionIndependentTimers()
    {
        var now = T0;
        var d = new Debouncer(() => now);
        d.ShouldEmitAfterStability("uplimit", 1000);
        d.ShouldEmitAfterStability("downlimit", 2000);
        now = now.AddSeconds(6);
        Assert.True(d.ShouldEmitAfterStability("uplimit", 1000));
        Assert.True(d.ShouldEmitAfterStability("downlimit", 2000));
    }

    [Fact] public void Debounce_ClockInjectable()
    {
        var now = T0;
        var d = new Debouncer(() => now);
        d.ShouldEmitAfterStability("uplimit", 1000);
        now = now.AddSeconds(5);
        Assert.True(d.ShouldEmitAfterStability("uplimit", 1000));
    }
}
