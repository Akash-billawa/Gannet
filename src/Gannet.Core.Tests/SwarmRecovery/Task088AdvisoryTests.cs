using System;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SwarmRecovery;

namespace Gannet.Core.Tests.SwarmRecovery;

// TASK 0.88 (F2 Slice 7): pure Core tests for edge-safe PEX/LSD advisory,
// private/unknown fail-safe invariants, curated public tracker defaults,
// and DHT advisory honesty.
public sealed class Task088AdvisoryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T5 = T0.AddMinutes(5);
    private readonly string _dir;

    public Task088AdvisoryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "sw088-adv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewDbPath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db");

    private static SwarmRecoveryConfig Cfg(bool master = true, bool pexLsdAdvisory = true)
        => new(1, master, 1024, 60000, 120000, 2, 600000,
            SubstituteTrackerList: null,
            EnablePexLsdAdvisory: pexLsdAdvisory,
            EnableTrackerSubstitution: true);

    private static StallSnapshot Snap(string id = "t1", long? completed = 1000,
        long? speed = 0, DateTimeOffset? now = null)
        => new(id, "active", completed, speed, 0, 0, false, true, now ?? T5);

    private static RecoveryProgressState StalledState(DateTimeOffset at)
        => new(1000, at.AddMinutes(-5), at.AddMinutes(-5), 0, null);

    [Fact]
    public void StalledPublicTorrent_EmitsSinglePexLsdAdvisoryPerEpisode()
    {
        var journal = new TorrentJournal(NewDbPath());
        var svc = new SwarmRecoveryService(Cfg(), clock: () => T5, journal: journal);

        var eval = svc.OnObserverSnapshot(Snap(), StalledState(T5), TorrentPrivacy.Public, svc.Config, T5);
        Assert.True(eval.IsStalled);

        svc.AdvisePexLsd("t1", T5);
        svc.AdvisePexLsd("t1", T5.AddSeconds(15));
        svc.AdvisePexLsd("t1", T5.AddSeconds(30));

        var advisories = journal.Query(kind: "swarm.flag_changed");
        Assert.Single(advisories);
        Assert.Contains("pex_lsd_global_add_only", advisories[0].evidence_json);

        // Config guard still prevents emission when EnablePexLsdAdvisory is false.
        var disabledJournal = new TorrentJournal(NewDbPath());
        var disabledSvc = new SwarmRecoveryService(Cfg(pexLsdAdvisory: false), clock: () => T5, journal: disabledJournal);
        disabledSvc.AdvisePexLsd("t1", T5);
        Assert.Empty(disabledJournal.Query(kind: "swarm.flag_changed"));
    }

    [Fact]
    public void StallClearsAndRestalls_EmitsPexLsdAdvisoryAgain()
    {
        var journal = new TorrentJournal(NewDbPath());
        var svc = new SwarmRecoveryService(Cfg(), clock: () => T5, journal: journal);

        // First stall episode -> 1 advisory.
        var stalled1 = svc.OnObserverSnapshot(Snap(completed: 1000, speed: 0, now: T5),
            StalledState(T5), TorrentPrivacy.Public, svc.Config, T5);
        Assert.True(stalled1.IsStalled);
        svc.AdvisePexLsd("t1", T5);
        svc.AdvisePexLsd("t1", T5.AddSeconds(10));
        Assert.Single(journal.Query(kind: "swarm.flag_changed"));

        // Stall clears (progress advances) -> edge flag resets.
        var t6 = T5.AddMinutes(1);
        var cleared = svc.OnObserverSnapshot(Snap(completed: 2500, speed: 5000, now: t6),
            StalledState(T5), TorrentPrivacy.Public, svc.Config, t6);
        Assert.False(cleared.IsStalled);

        // Re-stall -> emits a second advisory once for the new episode.
        var t12 = t6.AddMinutes(6);
        var stalled2 = svc.OnObserverSnapshot(Snap(completed: 2500, speed: 0, now: t12),
            new RecoveryProgressState(2500, t6, t6, 0, null), TorrentPrivacy.Public, svc.Config, t12);
        Assert.True(stalled2.IsStalled);
        svc.AdvisePexLsd("t1", t12);
        svc.AdvisePexLsd("t1", t12.AddSeconds(10));

        Assert.Equal(2, journal.Query(kind: "swarm.flag_changed").Count);
    }

    [Theory]
    [InlineData(TorrentPrivacy.Private)]
    [InlineData(TorrentPrivacy.Unknown)]
    public void PrivateAndUnknownTorrents_NeverAutoRecoverOnStall(TorrentPrivacy privacy)
    {
        var journal = new TorrentJournal(NewDbPath());
        var svc = new SwarmRecoveryService(Cfg(), clock: () => T5, journal: journal);

        var eval = svc.OnObserverSnapshot(Snap(id: "priv-1"), StalledState(T5), privacy, svc.Config, T5);
        Assert.True(eval.IsStalled);
        Assert.False(SwarmRecoveryEvaluator.MayAutoRecover(eval, svc.Config));
        Assert.Equal(0, svc.RecoveryRequestCount);
        Assert.Equal(0, svc.AppliedCount);
        Assert.Empty(journal.Query(kind: "swarm.recovery_requested"));
        Assert.Empty(journal.Query(kind: "swarm.restart_pending"));

        svc.AdvisePexLsd("priv-1", T5);
        Assert.Equal(0, svc.AppliedCount);
    }

    [Fact]
    public void DefaultTrackers_UsesCuratedListWithFallbackAndValidates()
    {
        Assert.Equal(8, TorrentPublicTrackers.Trackers.Count);
        Assert.Equal(TorrentPublicTrackers.Trackers.ToArray(), SwarmRecoveryConfig.DefaultTrackers.ToArray());
        Assert.Equal(TorrentPublicTrackers.Trackers.ToArray(), SwarmRecoveryConfig.Default.Trackers.ToArray());
        Assert.Empty(SwarmRecoveryConfig.Default.Validate());
        Assert.All(SwarmRecoveryConfig.DefaultTrackers, t => Assert.True(SwarmRecoveryConfig.IsValidTrackerUri(t)));

        var fallback = SwarmRecoveryConfig.ResolveDefaultTrackers(Array.Empty<string>());
        Assert.Equal(2, fallback.Count);
        Assert.All(fallback, t => Assert.True(SwarmRecoveryConfig.IsValidTrackerUri(t)));
    }

    [Fact]
    public void DhtAdvisory_StillContainsAria2Cannot()
    {
        Assert.Contains("aria2 CANNOT", SwarmFacts.DhtAdvisory, StringComparison.Ordinal);
        Assert.Contains("global DHT-enabled flag", SwarmFacts.DhtAdvisory, StringComparison.Ordinal);
        Assert.Contains("advisory only", SwarmFacts.PexLsdAdvisory, StringComparison.OrdinalIgnoreCase);
    }
}
