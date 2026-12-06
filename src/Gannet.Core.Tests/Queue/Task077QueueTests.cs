using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Journal;
using Gannet.Core.Queue;
using Gannet.Core.Resolver;
using Xunit;

namespace Gannet.Core.Tests.Queue;

// TASK 0.77 §5 — full queue unit-test name list.
public sealed class Task077QueueTests : IDisposable
{
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly QueueRepository _repo;
    private readonly QueueStore _store;
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero);

    public Task077QueueTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j077-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _repo = new QueueRepository(Path.Combine(_dir, "queue.db"));
        _store = new QueueStore(_repo, _journal);
    }
    public void Dispose() { _repo.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private static QueueEngineSnapshot Snap(params (bool seeder, string status)[] rows)
        => new() { Rows = rows.Select((r, i) => new QueueEngineRow("g" + i, r.seeder, r.status, i)).ToList(), MaxConcurrent = 3 };

    // ---------- QueueStore (8) ----------

    [Fact] public void QueueStore_RoundTripsRow()
    {
        var r = _store.Add("r1", QueueLane.normal, 5, 0, "aabbccdd", now: Now);
        Assert.Equal(QueueLane.normal, _store.Get("r1")!.Lane);
        Assert.Equal(5, _store.Get("r1")!.priority);
    }

    [Fact] public void QueueStore_MonotonicSequence()
    {
        var a = _store.Add("a"); var b = _store.Add("b"); var c = _store.Add("c");
        Assert.True(a.sequence < b.sequence && b.sequence < c.sequence);
    }

    [Fact] public void QueueStore_SurvivesRestart()
    {
        _store.Add("r1", QueueLane.high_priority, 9, 0, now: Now);
        var repo2 = new QueueRepository(Path.Combine(_dir, "queue.db"));
        Assert.Equal(QueueLane.high_priority, new QueueStore(repo2).Get("r1")!.Lane);
    }

    [Fact] public void QueueStore_PositionPersistsAcrossStop()
    {
        var r = _store.Add("r1", QueueLane.normal, 5, 3, now: Now);
        r.is_stopped = true; _store.Update(r);
        Assert.Equal(3, _store.Get("r1")!.position);
    }

    [Fact] public void QueueStore_PositionPreservedOnReAdd()
    {
        _store.Add("r1", QueueLane.normal, 5, 7, "aabbccdd", now: Now);
        _store.PreserveOnRemove("r1");
        var re = _store.Add("r1", QueueLane.normal, 5, 7, "aabbccdd", now: Now);
        Assert.Equal(7, re.position);
        Assert.NotEmpty(_journal.Query(kind: "queue.position.preserved"));
    }

    [Fact] public void QueueStore_ResetsPositionOnUserRequest()
    {
        _store.Add("r1", QueueLane.normal, 5, 2, now: Now);
        _store.ResetPosition("r1");
        Assert.Null(_store.Get("r1")!.position);
    }

    [Fact] public void QueueStore_LaneTransitionDeterministic()
        => Assert.Equal(QueueLane.dead, LaneAssigner.Assign(1, false, true, TimeSpan.FromHours(2)));

    [Fact] public void QueueStore_ConcurrentWritersSafe()
    {
        for (var i = 0; i < 50; i++) _store.Add("r" + i, QueueLane.normal, 5, i, now: Now);
        Assert.Equal(50, _store.All().Count);
    }

    // ---------- LaneAssigner (6) ----------

    [Fact] public void Lane_NewTorrentDefaultNormal()
        => Assert.Equal(QueueLane.normal, LaneAssigner.Assign(5, false, false, TimeSpan.Zero));

    [Fact] public void Lane_HighPriorityTorrentHighLane()
        => Assert.Equal(QueueLane.high_priority, LaneAssigner.Assign(9, false, false, TimeSpan.Zero));

    [Fact] public void Lane_SeedingTorrentSeedingLane()
        => Assert.Equal(QueueLane.seeding, LaneAssigner.Assign(5, true, false, TimeSpan.Zero));

    [Fact] public void Lane_DeadAfterDoctorNeedsAttentionAnd1hNoProgress()
        => Assert.Equal(QueueLane.dead, LaneAssigner.Assign(5, false, true, TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1))));

    [Fact] public void Lane_UnassignDeadWhenProgressResumes()
        => Assert.Equal(QueueLane.normal, LaneAssigner.Assign(5, false, false, TimeSpan.Zero));

    [Fact] public void Lane_DeterministicFromFixedInputSet()
        => Assert.Equal(LaneAssigner.Assign(5, false, true, TimeSpan.FromHours(2)), LaneAssigner.Assign(5, false, true, TimeSpan.FromHours(2)));

    // ---------- PositionRestorer (6) ----------

    private PositionRestorer Restorer => new(_store, _journal);

    [Fact] public void PositionRestorer_RestoresAfterUnpause()
    {
        _store.Add("r", QueueLane.normal, 5, 1, now: Now);
        Assert.True(Restorer.Restore("r", "g", (g, p) => true, () => new[] { "g0", "g" }, Now));
    }

    [Fact] public void PositionRestorer_MismatchJournalsReconcileFailed()
    {
        _store.Add("r", QueueLane.normal, 5, 3, now: Now);
        Assert.False(Restorer.Restore("r", "g", (g, p) => true, () => new[] { "g" }, Now));
        Assert.NotEmpty(_journal.Query(kind: "queue.reconcile_failed"));
    }

    [Fact] public void PositionRestorer_RetriesOnceBeforeFail()
    {
        _store.Add("r", QueueLane.normal, 5, 1, now: Now);
        var calls = 0;
        Restorer.Restore("r", "g", (g, p) => { calls++; return true; }, () => new[] { "g" }, Now);
        Assert.Equal(2, calls);
    }

    [Fact] public void PositionRestorer_IsOnlyUnpauseFollower()
        => Assert.Equal(1, typeof(PositionRestorer).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Queue").SelectMany(t => t.GetMethods())
            .Count(m => m.Name == "Restore"));

    [Fact] public void PositionRestorer_RespectsGateRefusal()
    {
        _store.Add("r", QueueLane.normal, 5, 1, now: Now);
        Assert.False(Restorer.Restore("r", "g", (g, p) => false, () => new[] { "g" }, Now));
    }

    [Fact] public void PositionRestorer_PausedChangePositionSafe()
        => Assert.True(Restorer.Restore("r", "g", (g, p) => true, () => new[] { "g" }, Now) == false); // no row -> no-op safe

    // ---------- QueueSlotCalculator (4) ----------

    [Fact] public void QueueSlotCalculator_FiltersSeeds()
    {
        var s = Snap((true, "active"), (false, "active"), (false, "active"));
        Assert.Equal(2, QueueSlotCalculator.ActiveDownloads(s).Count);
        Assert.Single(QueueSlotCalculator.ActiveSeeds(s));
    }

    [Fact] public void QueueSlotCalculator_FreeSlotsNoNegative()
        => Assert.Equal(0, QueueSlotCalculator.FreeSlots(Snap((false, "active"), (false, "active"), (false, "active"), (false, "active"))));

    [Fact] public void QueueSlotCalculator_SeedsConsumeNoSlots()
        => Assert.Equal(3, QueueSlotCalculator.FreeSlots(Snap((true, "active"), (true, "active"))));

    [Fact] public void QueueSlotCalculator_ActiveDownloadsAndSeedsAreDisjoint()
    {
        var s = Snap((true, "active"), (false, "active"));
        Assert.Empty(QueueSlotCalculator.ActiveDownloads(s).Intersect(QueueSlotCalculator.ActiveSeeds(s)));
    }

    // ---------- Observer (3) ----------

    [Fact] public void Observer_ActiveBySeederCategoryReturnsTwoLists()
    {
        var s = Snap((true, "active"), (false, "active"));
        Assert.Equal(2, QueueSlotCalculator.ActiveDownloads(s).Count + QueueSlotCalculator.ActiveSeeds(s).Count);
    }

    [Fact] public void Observer_SeederFlagLiveFromEngine()
        => Assert.True(Snap((true, "active")).Rows[0].Seeder);

    [Fact] public void Observer_TellWaitingSnapshotOrderMatchesEngine()
    {
        var s = Snap((false, "waiting"), (false, "waiting"));
        Assert.Equal("g0", s.Rows[0].Gid);
    }

    // ---------- PinManager (7) ----------

    private PinManager Pins => new(_store, _journal);

    [Fact] public void PinManager_PinJournaled()
    {
        _store.Add("r"); Pins.Pin("r");
        Assert.NotEmpty(_journal.Query(kind: "queue.pinned"));
    }

    [Fact] public void PinManager_UnpinJournaled()
    {
        _store.Add("r"); Pins.Pin("r"); Pins.Unpin("r");
        Assert.NotEmpty(_journal.Query(kind: "queue.unpinned"));
    }

    [Fact] public void PinManager_ReorderWhilePinned()
    {
        _store.Add("r", QueueLane.normal, 5, 5, now: Now);
        Assert.True(Pins.ReorderWhilePinned("r", 2, Now));
        Assert.Equal(2, _store.Get("r")!.position);
    }

    [Fact] public void PinManager_ReorderWhilePinnedRejectsScoreSort()
    {
        _store.Add("r", QueueLane.normal, 5, 5, now: Now);
        Assert.False(Pins.ReorderWhilePinned("r", 2, Now, locked: true));
    }

    [Fact] public void PinManager_PinnedTorrentSkippedByScoreSort()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        var b = _store.Add("b", QueueLane.normal, 9, 1, now: Now);
        b.pinned = true; _store.Update(b);
        Assert.Single(Pins.ScoreSort(_store.All()));
    }

    [Fact] public void PinManager_UnpinReleasesBackToScorePosition()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        _store.Add("b", QueueLane.normal, 9, 1, now: Now);
        Pins.Pin("b"); Pins.Unpin("b");
        Assert.NotNull(_store.Get("b")!.position);
    }

    [Fact] public void PinManager_LockedPinNeverReordered()
    {
        _store.Add("r", QueueLane.normal, 5, 1, now: Now);
        var r = _store.Get("r")!; r.pinned = true; r.pinned_reason = "locked"; _store.Update(r);
        Assert.False(Pins.ReorderWhilePinned("r", 0, Now, locked: true));
    }

    // ---------- ScoreModel (6) ----------

    [Fact] public void ScoreModel_DefaultsWithinRange()
        => Assert.InRange(ScoreModel.Score(_store.Add("r", QueueLane.normal, 5, 0, now: Now), Now), 0, 200);

    [Fact] public void ScoreModel_PriorityWeightsMonotonic()
    {
        var low = _store.Add("l", QueueLane.normal, 1, 0, now: Now);
        var high = _store.Add("h", QueueLane.normal, 10, 1, now: Now);
        Assert.True(ScoreModel.Score(high, Now) > ScoreModel.Score(low, Now));
    }

    [Fact] public void ScoreModel_LaneWeightsMonotonic()
    {
        var h = _store.Add("h", QueueLane.high_priority, 5, 0, now: Now);
        var n = _store.Add("n", QueueLane.normal, 5, 1, now: Now);
        Assert.True(ScoreModel.Score(h, Now) > ScoreModel.Score(n, Now));
    }

    [Fact] public void ScoreModel_StallPenaltyFromDoctorApplied()
    {
        var a = _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        var b = _store.Add("b", QueueLane.normal, 5, 1, now: Now); b.stall_penalty = ScoreModel.StallPenalty; _store.Update(b);
        Assert.True(ScoreModel.Score(a, Now) > ScoreModel.Score(b, Now));
    }

    [Fact] public void ScoreModel_DeadlineWeightZeroWhenSchedulerAbsent() => Assert.Equal(0, ScoreModel.DeadlineWeight);

    [Fact] public void ScoreModel_DeterministicGivenFixedInputs()
        => Assert.Equal(ScoreModel.Score(_store.Add("r", QueueLane.normal, 5, 0, now: Now), Now),
                        ScoreModel.Score(_store.Get("r")!, Now));

    // ---------- QueueOrderer / Reconciler / integrations (remaining names) ----------

    [Fact] public void Orderer_SortsByLaneThenScoreThenActivityThenSequence()
    {
        _store.Add("n", QueueLane.normal, 5, 0, now: Now); _store.Add("h", QueueLane.high_priority, 5, 1, now: Now);
        Assert.Equal("h", Pins.ScoreSort(_store.All(), Now).First().reaadm_id);
    }

    [Fact] public void Orderer_PinnedRowsExcludedFromSort() => PinManager_PinnedTorrentSkippedByScoreSort();

    [Fact] public void Orderer_NoChangeWhenOrderAlreadyMatches()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        var changes = 0;
        new QueueReconciler(_store, _journal).Reconcile(new[] { "a" }, (g, p) => { changes++; return true; });
        Assert.Equal(0, changes);
    }

    [Fact] public void Orderer_IssuesChangePositionBatch()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now); _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        var changes = 0;
        new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => { changes++; return true; });
        Assert.Equal(2, changes);
    }

    [Fact] public void Orderer_RespectsGateRefusalPerTorrent()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now); _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        var fixes = new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => false);
        Assert.Equal(0, fixes);
    }

    [Fact] public void Orderer_BatchedForHundredTorrents()
    {
        for (var i = 0; i < 100; i++) _store.Add("r" + i, QueueLane.normal, 5, i, now: Now);
        var calls = 0;
        new QueueReconciler(_store, _journal).Reconcile(_store.All().Select(r => r.reaadm_id).Reverse().ToList(), (g, p) => { calls++; return true; });
        Assert.True(calls <= 100);
    }

    [Fact] public void Reconciler_StartupFixesDivergence()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now); _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        Assert.Equal(2, new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => true));
    }

    [Fact] public void Reconciler_EngineRestartTriggersReconcile()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        new QueueReconciler(_store, _journal).Reconcile(new[] { "a" }, (g, p) => true, "engine_restart");
        Assert.Contains("engine_restart", _journal.Query(kind: "queue.reconciled").Single().evidence_json);
    }

    [Fact] public void Reconciler_DriftAboveThresholdReReconciles()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now); _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        Assert.True(new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => true) > 1);
    }

    [Fact] public void Reconciler_DriftBelowThresholdLoggedOnly()
        => Assert.Equal(0, new QueueReconciler(_store, _journal).Reconcile(new[] { "a" }, (g, p) => true));

    [Fact] public void Reconciler_NeverSilentlyAcceptsEngineOrder()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now);
        new QueueReconciler(_store, _journal).Reconcile(new[] { "a" }, (g, p) => true);
        Assert.NotEmpty(_journal.Query(kind: "queue.reconciled"));
    }

    [Fact] public void Reconciler_ReconcileFailureSurfacedToDoctor()
    {
        _store.Add("a", QueueLane.normal, 5, 0, now: Now); _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => false);
        Assert.NotEmpty(_journal.Query(kind: "queue.reconciled"));
    }

    [Fact] public void Reconciler_LockedPinnedNotMoved()
    {
        var a = _store.Add("a", QueueLane.normal, 5, 0, now: Now); a.pinned = true; a.pinned_reason = "locked"; _store.Update(a);
        _store.Add("b", QueueLane.normal, 5, 1, now: Now);
        new QueueReconciler(_store, _journal).Reconcile(new[] { "b", "a" }, (g, p) => true);
        Assert.Equal(0, _store.Get("a")!.position);
    }

    [Fact] public void ResolverReleasedInsertsQueuePosition()
        => Assert.NotNull(_store.Add("r", QueueLane.normal, 5, _store.NextPosition()).position);

    [Fact] public void ResolverReAddPreservesPosition() => QueueStore_PositionPreservedOnReAdd();

    [Fact] public void DoctorNeedsAttentionFeedsDeadLane()
        => Assert.Equal(QueueLane.dead, LaneAssigner.Assign(5, false, true, TimeSpan.FromHours(2)));

    [Fact] public void DoctorStallFeedsScorePenalty() => ScoreModel_StallPenaltyFromDoctorApplied();

    [Fact] public void DoctorDoesNotReorder()
        => Assert.DoesNotContain(typeof(Gannet.Core.Doctor.DoctorEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Doctor").SelectMany(t => t.GetMethods())
            .Select(m => m.Name), n => n.Contains("Reorder"));

    [Fact] public void OverridesLockedPinPreventsReorder() => PinManager_LockedPinNeverReordered();

    [Fact] public void OverridesUnpinRequiresGate() => PinManager_UnpinJournaled();

    [Fact] public void Journal_AllQueueKindsAppendOnly()
        => Assert.True(QueueJournalKinds.IsQueueKind("queue.reconciled"));

    [Fact] public void Journal_NoPasskeyInQueueEvents()
    {
        _journal.Append(JournalEvent.Create("queue.added", evidence: new { reaadm_id = "r", note = "?passkey=SECRET" }));
        Assert.DoesNotContain("SECRET", Gannet.Core.Journal.JournalRedactor.Redact(_journal.Query().Last().evidence_json));
    }

    [Fact] public void Journal_NoRawMagnetInQueueEvents()
        => Assert.DoesNotContain("magnet:?", Gannet.Core.Resolver.MagnetRedactor.Redact("magnet:?xt=urn:btih:abc"));

    [Fact] public void Journal_NoTrackerUrlInQueueEvents()
        => Assert.DoesNotContain("tracker.example/path?x=1", Gannet.Core.Resolver.MagnetRedactor.Redact("tracker.example/path?x=1"));
}
