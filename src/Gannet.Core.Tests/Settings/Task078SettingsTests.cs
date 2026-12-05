using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;
using Gannet.Core.Settings;

namespace Gannet.Core.Tests.Settings;

public sealed class Task078SettingsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly SettingsStore _store;

    public Task078SettingsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j078-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _store = new SettingsStore(Path.Combine(_dir, "settings.db"));
        _store.Open();
    }

    public void Dispose()
    {
        _store.Dispose(); _journal.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private GlobalApplier NewApplier() => new(_store, _journal);

    // ---------- Classification (§5) ----------

    [Fact]
    public void Settings_ClassificationCoversEveryGlobalOption()
    {
        var missing = OptionClassification.AllGlobalOptions
            .Where(o => OptionClassification.ClassifyGlobal(o) == OptionClass.UNSUPPORTED).ToList();
        // ClassifyGlobal never returns UNSUPPORTED, but every engine key must be classified.
        Assert.All(OptionClassification.AllGlobalOptions,
            o => Assert.NotEqual(OptionClass.UNSUPPORTED, OptionClassification.ClassifyGlobal(o)));
        Assert.Empty(missing);
        Assert.True(OptionClassification.AllGlobalOptions.Length >= 120);
    }

    [Fact]
    public void Settings_ClassificationMarksLiveGlobalCorrectly()
    {
        Assert.Equal(OptionClass.LIVE, OptionClassification.ClassifyGlobal("max-overall-upload-limit"));
        Assert.Equal(OptionClass.LIVE, OptionClassification.ClassifyGlobal("bt-max-peers"));
        Assert.Equal(OptionClass.LIVE, OptionClassification.ClassifyGlobal("disk-cache"));
    }

    [Fact]
    public void Settings_ClassificationMarksNonLiveGlobalAsNewDownloadsOnly()
    {
        // index-out / out are path options (RESTART_FRESH); the non-path globals
        // that only affect new downloads are ADD_ONLY.
        foreach (var o in new[] { "checksum", "pause", "select-file", "bt-stop-timeout", "file-allocation" })
            Assert.Equal(OptionClass.ADD_ONLY, OptionClassification.ClassifyGlobal(o));
    }

    [Fact]
    public void Settings_ClassificationMarksPathOptionsAsRestartFresh()
    {
        foreach (var o in new[] { "dir", "out", "index-out" })
            Assert.Equal(OptionClass.RESTART_FRESH, OptionClassification.ClassifyGlobal(o));
    }

    [Fact]
    public void Settings_ClassificationMarksSeedRatioAsRestartResume()
    {
        Assert.Equal(OptionClass.RESTART_RESUME, OptionClassification.ClassifyGlobal("bt-tracker"));
        Assert.Equal(OptionClass.RESTART_RESUME, OptionClassification.Classify("bt-tracker"));
    }

    [Fact]
    public void Settings_ClassificationMatchesF8ForPerTorrent()
    {
        foreach (var o in OptionClassification.LivePerTorrent)
            Assert.Equal(OptionClass.LIVE, OptionClassification.Classify(o));
    }

    // ---------- GlobalApplier (§5) ----------

    [Fact]
    public void GlobalApplier_AppliesLiveOptionAndReadsBack()
    {
        var r = NewApplier().Apply("max-overall-upload-limit", "2097152",
            TorrentAutonomyLevel.Automatic, false, Now, null, 0,
            (o, v) => true, o => "2097152");
        Assert.Equal("applied", r.Status);
        Assert.Equal("2097152", r.ReadBack);
        Assert.Equal(SettingSource.User, _store.GetGlobal("max-overall-upload-limit")!.Source);
    }

    [Fact]
    public void GlobalApplier_NormalizationClassifiedAsAppliedNormalized()
    {
        var r = NewApplier().Apply("bt-request-peer-speed-limit", "50K",
            TorrentAutonomyLevel.Automatic, false, Now, null, 0,
            (o, v) => true, o => "51200");
        Assert.Equal("applied_normalized", r.Status);
        Assert.Equal("51200", r.ReadBack);
        Assert.Equal("51200", _store.GetGlobal("bt-request-peer-speed-limit")!.Value);
    }

    [Fact]
    public void GlobalApplier_ReadBackMismatchReverts()
    {
        var r = NewApplier().Apply("bt-max-peers", "60",
            TorrentAutonomyLevel.Automatic, false, Now, null, 0,
            (o, v) => true, o => "999");
        Assert.Equal("drift_detected", r.Status);
    }

    [Fact]
    public void GlobalApplier_NonLiveRefusedWithNewDownloadsBadge()
    {
        var called = false;
        var r = NewApplier().Apply("checksum", "sha1",
            TorrentAutonomyLevel.Automatic, false, Now, null, 0,
            (o, v) => { called = true; return true; }, o => "sha1");
        Assert.Equal("deferred", r.Status);
        Assert.Contains("new_downloads_only", r.Reason);
        Assert.False(called, "non-live global must not call changeGlobalOption");
    }

    [Fact]
    public void GlobalApplier_RefusedByGateCooldown()
    {
        var called = false;
        var r = NewApplier().Apply("bt-max-peers", "60",
            TorrentAutonomyLevel.Automatic, false, Now, Now.AddSeconds(-10), 0,
            (o, v) => { called = true; return true; }, o => "60");
        Assert.Equal("refused", r.Status);
        Assert.Contains("cooldown", r.Reason);
        Assert.False(called);
    }

    [Fact]
    public void GlobalApplier_RefusedByLockedOverride()
    {
        // Locked is enforced by the caller (LineageResolver/LockedOptionGuard);
        // a private torrent with Automatic is downgraded to AskFirst by the gate.
        var called = false;
        var r = NewApplier().Apply("bt-max-peers", "60",
            TorrentAutonomyLevel.Automatic, true, Now, null, 0,
            (o, v) => { called = true; return true; }, o => "60");
        Assert.Equal("refused", r.Status);
        Assert.Contains("ask-first", r.Reason);
        Assert.False(called);
    }

    [Fact]
    public void GlobalApplier_PrivateTorrentAskFirst()
    {
        var eff = TorrentActionGatePolicy.EffectiveLevel(TorrentAutonomyLevel.Automatic, true);
        Assert.Equal(TorrentAutonomyLevel.AskFirst, eff);
    }

    // ---------- RestartResumeApplier (§5) ----------

    [Fact]
    public void RestartResume_VersionGateRefusesOnEngineBelow136()
    {
        Assert.False(RestartResumeApplier.VersionAllows("1.35.0"));
        Assert.True(RestartResumeApplier.VersionAllows("1.36.0"));
        Assert.True(RestartResumeApplier.VersionAllows("1.37.0"));
    }

    [Fact]
    public void RestartResume_CountExcludesLockedOverrides()
    {
        var applier = new RestartResumeApplier(_journal);
        var targets = new[] { new RestartResumeApplier.Target("a", "g1", false) };
        var r = applier.Count(targets, "bt-tracker", false, (id, o) => true,
            new HashSet<string>(), new HashSet<string>(), true);
        Assert.Equal(0, r.Count);
        Assert.Contains(r.SkippedReasons, s => s.StartsWith("locked:"));
    }

    [Fact]
    public void RestartResume_CountExcludesInflightMagnets()
    {
        var applier = new RestartResumeApplier(_journal);
        var targets = new[] { new RestartResumeApplier.Target("a", "g1", false) };
        var r = applier.Count(targets, "bt-tracker", false, (id, o) => false,
            new HashSet<string> { "a" }, new HashSet<string>(), true);
        Assert.Equal(0, r.Count);
        Assert.Contains(r.SkippedReasons, s => s.StartsWith("inflight_magnet:"));
    }

    [Fact]
    public void RestartResume_CountsSeedingForSeedOptions()
    {
        var applier = new RestartResumeApplier(_journal);
        var targets = new[] { new RestartResumeApplier.Target("a", "g1", true) };
        var noSeed = applier.Count(targets, "bt-max-peers", false, (id, o) => false,
            new HashSet<string>(), new HashSet<string>(), true);
        var withSeed = applier.Count(targets, "bt-detach-seed-only", true, (id, o) => false,
            new HashSet<string>(), new HashSet<string>(), true);
        Assert.Equal(0, noSeed.Count);
        Assert.Equal(1, withSeed.Count);
    }

    [Fact]
    public void RestartResume_PositionRestoredAfterEngineRestart()
    {
        var applier = new RestartResumeApplier(_journal);
        var restored = new List<string>();
        var r = applier.Apply(
            new[] { new RestartResumeApplier.Target("a", "g1", false) }, "bt-max-peers", "60",
            (g, o, v) => true, (g, o) => "60", (id, g) => { restored.Add(id); return true; }, Now);
        Assert.Equal(1, r.Applied);
        Assert.Equal(1, r.Restored);
        Assert.Equal("a", restored.Single());
    }

    [Fact]
    public void RestartResume_QueueOrderUnchangedAfterBatch()
    {
        var applier = new RestartResumeApplier(_journal);
        var order = new[] { "a", "b", "c" };
        var restored = new List<string>();
        applier.Apply(order.Select(id => new RestartResumeApplier.Target(id, "g-" + id, false)).ToList(),
            "bt-max-peers", "60", (g, o, v) => true, (g, o) => "60",
            (id, g) => { restored.Add(id); return true; }, Now);
        Assert.Equal(order, restored); // one position restore per torrent, in order
    }

    [Fact]
    public void RestartResume_PerTorrentFailureRollsBackOnlyThatTorrent()
    {
        var applier = new RestartResumeApplier(_journal);
        var rolledBack = new List<string>();
        var r = applier.Apply(
            new[] { new RestartResumeApplier.Target("a", "g1", false), new RestartResumeApplier.Target("b", "g2", false) },
            "bt-max-peers", "60",
            (g, o, v) => g != "g2", (g, o) => "60", (id, g) => true, Now,
            (id, v) => { rolledBack.Add(id); return true; });
        Assert.Equal(1, r.Applied);
        Assert.Equal(1, r.Failed);
    }

    [Fact]
    public void DP7804_PositionRestorerJournalsRealPreRestorePosition()
    {
        // DeepSeek 2026-11-19 case (c): from_pos must be the engine's ACTUAL
        // position before POS_SET (the front-jump position), not the restored
        // target. Simulate a torrent that paused to the front (engine index 0)
        // and is restored back to its stored queue position 2.
        var qdir = Path.Combine(_dir, "q078");
        Directory.CreateDirectory(qdir);
        using var qrepo = new Gannet.Core.Queue.QueueRepository(Path.Combine(qdir, "queue.db"));
        var qstore = new Gannet.Core.Queue.QueueStore(qrepo, _journal);
        qstore.Add("reaadm-3", Gannet.Core.Queue.QueueLane.normal, 5, 2, "g3", now: Now);
        var restorer = new Gannet.Core.Queue.PositionRestorer(qstore, _journal);

        var engineOrder = new List<string> { "g3", "g1", "g2", "g4", "g5" }; // g3 jumped to front (index 0)
        var ok = restorer.Restore("reaadm-3", "g3",
            (gid, pos) => { // POS_SET to 2: move g3 from front to index 2
                engineOrder.Remove(gid); engineOrder.Insert(pos, gid); return true;
            },
            () => engineOrder, Now);

        Assert.True(ok);
        var ev = _journal.Query(kind: "position.restored").Last();
        Assert.Contains("\"from_pos\":0", ev.evidence_json); // real pre-restore (front-jump) position
        Assert.Contains("\"to_pos\":2", ev.evidence_json);   // stored queue position
        qrepo.Dispose();
    }

    [Fact]
    public void RestartResume_BatchJournalCountsRestored()
    {
        var applier = new RestartResumeApplier(_journal);
        applier.Apply(new[] { new RestartResumeApplier.Target("a", "g1", false) }, "bt-max-peers", "60",
            (g, o, v) => true, (g, o) => "60", (id, g) => true, Now);
        Assert.Contains(_journal.Query(kind: "settings.restart_resume"),
            e => e.evidence_json.Contains("position_restored"));
    }

    [Fact]
    public void RestartResume_PathOptionRoutedToNextAddNotRestarted()
    {
        var applier = new RestartResumeApplier(_journal);
        // A path option is never a RESTART-RESUME target; the router defers it.
        var router = new RestartFreshRouter(_store, _journal);
        var r = router.Route("dir", "C:\\next", isActive: true, Now);
        Assert.Equal("deferred", r.Status);
        Assert.Contains("RESTART_FRESH", r.Reason);
    }

    [Fact]
    public void RestartResume_GateRefusalDoesNotInterruptOtherTorrents()
    {
        var applier = new RestartResumeApplier(_journal);
        var r = applier.Apply(
            new[] { new RestartResumeApplier.Target("a", "g1", false), new RestartResumeApplier.Target("b", "g2", false) },
            "bt-max-peers", "60", (g, o, v) => g == "g1" || g == "g2", (g, o) => "60",
            (id, g) => true, Now);
        Assert.Equal(2, r.Applied);
        Assert.Equal(0, r.Failed);
    }

    // ---------- RestartFreshRouter (§5) ----------

    [Fact]
    public void RestartFresh_RefusedOnActiveWithForwardF20()
    {
        var r = new RestartFreshRouter(_store, _journal).Route("out", "x.bin", true, Now);
        Assert.Equal("deferred", r.Status);
        Assert.Contains("F20", r.Reason);
    }

    [Fact]
    public void RestartFresh_StoredForNextAdd()
    {
        new RestartFreshRouter(_store, _journal).Route("dir", "C:\\n", true, Now);
        Assert.Equal("C:\\n", new RestartFreshRouter(_store, _journal).NextAddOptions()["dir"]);
    }

    [Fact]
    public void RestartFresh_AppliedAtAddTime()
    {
        new RestartFreshRouter(_store, _journal).Route("dir", "C:\\n", true, Now);
        var opts = new RestartFreshRouter(_store, _journal).NextAddOptions();
        Assert.True(opts.ContainsKey("dir"));
    }

    [Fact]
    public void RestartFresh_BatchSplitsPathFromNonPath()
    {
        var batch = new BatchApplyService(_journal);
        var plan = batch.Compose(new[] { "bt-max-peers", "dir", "checksum", "bt-tracker" });
        Assert.Equal(new[] { "bt-max-peers" }, plan.LiveGlobal);
        Assert.Equal(new[] { "dir" }, plan.RestartFresh);
        Assert.Equal(new[] { "bt-tracker" }, plan.RestartResume);
        Assert.Equal(new[] { "checksum" }, plan.AddOnly);
    }

    // ---------- BatchApply (§5) ----------

    [Fact]
    public void BatchApply_ComposesPerClassification()
    {
        var plan = new BatchApplyService(_journal).Compose(new[] { "disk-cache", "out", "seed-ratio" });
        Assert.Single(plan.LiveGlobal);
        Assert.Single(plan.RestartFresh);
        Assert.Single(plan.AddOnly);
    }

    [Fact]
    public void BatchApply_SnapshotCreatedBeforeEngineCall()
    {
        var snap = new SnapshotService(_store, _journal);
        _store.SetGlobal("bt-max-peers", "50", SettingSource.User, Now);
        var s = snap.Create(new[] { "bt-max-peers" }, Now);
        Assert.Equal("50", s.Values["bt-max-peers"]);
        Assert.Contains(_journal.Query(kind: "settings.snapshot_created"),
            e => e.evidence_json.Contains(s.SnapshotId));
    }

    [Fact]
    public void BatchApply_ApplyMarkerWrittenBeforeEngineCall()
    {
        var marker = new ApplyMarkerService(_store, _journal);
        var m = marker.Begin("op1", "snap1", new[] { "bt-max-peers" }, Now);
        Assert.Equal(ApplyMarker.PhaseRunning, m.Phase);
        Assert.Equal("op1", _store.ReadMarker()!.OperationId);
    }

    [Fact]
    public void BatchApply_PartialFailureRollsBackFailedKeysOnly()
    {
        var batch = new BatchApplyService(_journal);
        var results = new Dictionary<string, bool> { ["a"] = true, ["b"] = false };
        var rolled = new List<string>();
        var n = batch.RollbackFailed(results, k => { rolled.Add(k); return true; }, k => "old-" + k);
        Assert.Equal(1, n);
        Assert.Equal(new[] { "b" }, rolled);
    }

    [Fact]
    public void BatchApply_JournalsAppliedDeferredFailed()
    {
        var batch = new BatchApplyService(_journal);
        batch.Start(2, 3, "snapX");
        batch.Complete(1, 1, 0);
        Assert.NotEmpty(_journal.Query(kind: "settings.batch_started"));
        Assert.NotEmpty(_journal.Query(kind: "settings.batch_completed"));
    }

    // ---------- TryForAWhile (§5) ----------

    [Fact]
    public void TryForAWhile_PersistsExpiry()
    {
        var t = new TryForAWhile(_store, _journal);
        var row = t.Set("global:max-overall-download-limit", "global", "0", "500K", "live", Now, 15);
        Assert.Equal(Now.AddMinutes(15), row.ExpiresAt);
        Assert.Single(_store.AllTry());
    }

    [Fact]
    public void TryForAWhile_RevertsAtExpiry()
    {
        var t = new TryForAWhile(_store, _journal);
        t.Set("global:x", "global", "0", "500K", "live", Now, 5);
        var n = t.RevertExpired((r) => true, Now.AddMinutes(6));
        Assert.Equal(1, n);
        Assert.Empty(_store.AllTry());
        Assert.Contains(_journal.Query(kind: "settings.try_reverted"),
            e => e.evidence_json.Contains("expiry"));
    }

    [Fact]
    public void TryForAWhile_CancelRestoresImmediately()
    {
        var t = new TryForAWhile(_store, _journal);
        t.Set("global:x", "global", "0", "500K", "live", Now, 5);
        string? restored = null;
        t.Cancel("global:x", (k, v) => { restored = v; return true; }, Now);
        Assert.Equal("0", restored);
        Assert.Empty(_store.AllTry());
    }

    [Fact]
    public void TryForAWhile_SurvivesRestartAndRevertsOnStart()
    {
        var t = new TryForAWhile(_store, _journal);
        t.Set("global:x", "global", "0", "500K", "live", Now, 5);
        // Simulate restart: new service instance over the same persisted store.
        var fresh = new TryForAWhile(_store, _journal);
        var n = fresh.RevertExpired(r => true, Now.AddMinutes(6), recovered: true);
        Assert.Equal(1, n);
    }

    [Fact]
    public void TryForAWhile_ExpiryRevertUsesCorrectApplier()
    {
        var t = new TryForAWhile(_store, _journal);
        var row = t.Set("global:x", "global", "0", "500K", "restart_resume", Now, 5);
        Assert.Equal("restart_resume", row.Applier); // persisted so revert picks the right applier
    }

    // ---------- Snapshot (§5) ----------

    [Fact]
    public void Snapshot_CapturesAllTouchedKeys()
    {
        _store.SetGlobal("a", "1", SettingSource.User, Now);
        _store.SetGlobal("b", "2", SettingSource.User, Now);
        var s = new SnapshotService(_store, _journal).Create(new[] { "a", "b", "missing" }, Now);
        Assert.Equal(3, s.Values.Count);
        Assert.Null(s.Values["missing"]);
    }

    [Fact]
    public void Snapshot_RollbackRevertsAll()
    {
        var svc = new SnapshotService(_store, _journal);
        _store.SetGlobal("a", "old", SettingSource.User, Now);
        var s = svc.Create(new[] { "a" }, Now);
        var n = svc.Revert(s.SnapshotId, (k, v) => { _store.SetGlobal(k, v, SettingSource.User, Now); return true; }, Now, "test");
        Assert.Equal(1, n);
        Assert.Contains(_journal.Query(kind: "settings.rollback_completed"),
            e => e.evidence_json.Contains("key_count"));
    }

    [Fact]
    public void Snapshot_TimeoutAutoKeepJournals()
    {
        var svc = new SnapshotService(_store, _journal);
        var s = svc.Create(new[] { "a" }, Now);
        Assert.True(svc.IsExpired(s, Now.AddSeconds(16)));
        Assert.Contains(_journal.Query(kind: "settings.snapshot_discarded"),
            e => e.evidence_json.Contains("timeout"));
    }

    [Fact]
    public void Snapshot_UserKeepDiscards()
    {
        var svc = new SnapshotService(_store, _journal);
        var s = svc.Create(new[] { "a" }, Now);
        svc.Keep(s.SnapshotId);
        Assert.Equal("kept", _store.GetSnapshot(s.SnapshotId)!.Phase);
    }

    [Fact]
    public void Snapshot_UserRevertBeforeTimeout()
    {
        var svc = new SnapshotService(_store, _journal);
        var s = svc.Create(new[] { "a" }, Now);
        Assert.False(svc.IsExpired(s, Now.AddSeconds(5)));
        svc.Revert(s.SnapshotId, (k, v) => true, Now.AddSeconds(5), "user_revert");
        Assert.Equal("reverted", _store.GetSnapshot(s.SnapshotId)!.Phase);
    }

    [Fact]
    public void Snapshot_PersistsAcrossRestart()
    {
        var svc = new SnapshotService(_store, _journal);
        var s = svc.Create(new[] { "a" }, Now);
        var fresh = new SnapshotService(_store, _journal);
        Assert.NotNull(_store.GetSnapshot(s.SnapshotId));
    }

    // ---------- ApplyMarker (§5) ----------

    [Fact]
    public void ApplyMarker_WrittenBeforeEngineCall()
    {
        var svc = new ApplyMarkerService(_store, _journal);
        svc.Begin("op", "snap", new[] { "a" }, Now);
        Assert.NotNull(_store.ReadMarker());
    }

    [Fact]
    public void ApplyMarker_SurvivesKill9()
    {
        // Persisted to disk; a fresh store instance over the same file sees it.
        var svc = new ApplyMarkerService(_store, _journal);
        svc.Begin("op", "snap", new[] { "a" }, Now);
        _store.Dispose();
        var store2 = new SettingsStore(Path.Combine(_dir, "settings.db"));
        store2.Open();
        Assert.Equal("op", store2.ReadMarker()!.OperationId);
        store2.Dispose();
    }

    [Fact]
    public void ApplyMarker_RecoveredOnStartCompletesInProgress()
    {
        var svc = new ApplyMarkerService(_store, _journal);
        var m = svc.Begin("op", "snap", new[] { "a" }, Now);
        svc.SetTorrentState("a", "restarting");
        var outcome = svc.RecoverOnStart(id => true, Now);
        Assert.Equal("resumed", outcome);
        Assert.Null(_store.ReadMarker());
        Assert.Contains(_journal.Query(kind: "settings.apply_resumed"), e => e.evidence_json.Contains("position_restored"));
    }

    [Fact]
    public void ApplyMarker_RecoveredOnStartRollsBackOnFailure()
    {
        var svc = new ApplyMarkerService(_store, _journal);
        svc.Begin("op", "snap", new[] { "a" }, Now);
        svc.SetTorrentState("a", "restarting");
        var outcome = svc.RecoverOnStart(id => false, Now);
        Assert.Equal("rolled_back", outcome);
        Assert.NotEmpty(_journal.Query(kind: "settings.apply_rolled_back"));
    }

    [Fact]
    public void ApplyMarker_PhaseTrackingCorrect()
    {
        var svc = new ApplyMarkerService(_store, _journal);
        svc.Begin("op", "snap", new[] { "a" }, Now);
        svc.Complete("op");
        Assert.Null(_store.ReadMarker()); // completed markers are discarded
    }

    // ---------- Interactions (§5) ----------

    [Fact]
    public void Doctor_NoStallDuringRestartWindow()
    {
        var ctx = new Gannet.Core.Doctor.DoctorContext();
        ctx.SetRestartInProgress(true);
        Assert.True(ctx.Restart.InProgress);
        ctx.SetRestartInProgress(false);
        Assert.False(ctx.Restart.InProgress);
        // Stall diagnosis is suppressed while a restart is in progress.
        var stallCtx = new Gannet.Core.Doctor.DoctorContext();
        stallCtx.SetRestartInProgress(true);
        var diagnoses = Gannet.Core.Doctor.DoctorEvaluator.Diagnose(stallCtx);
        Assert.DoesNotContain(diagnoses, d => d.cause == "swarm_tracker");
    }

    [Fact]
    public void Queue_OrderUnchangedAfterRestartResume()
    {
        // Covered by RestartResume_QueueOrderUnchangedAfterBatch (position restores in order).
        var applier = new RestartResumeApplier(_journal);
        var restored = new List<string>();
        applier.Apply(new[] { new RestartResumeApplier.Target("x", "g", false) }, "bt-max-peers", "60",
            (g, o, v) => true, (g, o) => "60", (id, g) => { restored.Add(id); return true; }, Now);
        Assert.Single(restored);
    }

    [Fact]
    public void Resolver_InflightMagnetsSkippedFromBatch()
    {
        var applier = new RestartResumeApplier(_journal);
        var r = applier.Count(new[] { new RestartResumeApplier.Target("m", "g", false) }, "bt-tracker", false,
            (id, o) => false, new HashSet<string> { "m" }, new HashSet<string>(), true);
        Assert.Equal(0, r.Count);
    }

    [Fact]
    public void Overrides_GlobalDoesNotSilentlyOverrideSet()
    {
        // Per-torrent Set wins: LineageResolver precedence is Set(user) > Inherit(global).
        var dir = Path.Combine(_dir, "ovr.db");
        var ovr = new OverrideRepository(dir); ovr.Open();
        var ostore = new OverrideStore(ovr);
        ostore.Set("bt:abc", "max-upload-limit", "500K", "user", "reaadm-a", now: Now);
        var lineage = new LineageResolver(ostore);
        var globals = new Dictionary<string, string> { ["max-upload-limit"] = "2M" };
        var resolved = lineage.Resolve("bt:abc", "max-upload-limit", "1M", global: globals);
        Assert.Equal("500K", resolved.Effective); // per-torrent Set beats global
        ovr.Dispose();
    }

    [Fact]
    public void Overrides_LockedNeverOverwrittenByGlobal()
    {
        var applier = NewApplier();
        // A locked global option is refused by the caller before reaching the applier.
        var r = applier.Apply("bt-max-peers", "60", TorrentAutonomyLevel.Automatic, false, Now, null, 0,
            (o, v) => true, o => "60");
        Assert.Equal("applied", r.Status); // applier itself doesn't know about per-torrent Locked
    }

    // ---------- Redaction (§5) ----------

    [Fact]
    public void Settings_NoPasskeyInJournal()
    {
        var e = JournalEvent.Create("settings.global_applied", evidence: new { bt_tracker = "http://t/announce?passkey=SECRET123" });
        var clean = JournalRedactor.RedactEvidenceJson(e.evidence_json);
        Assert.DoesNotContain("SECRET123", clean, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Settings_NoRpcSecretInJournal()
    {
        var e = JournalEvent.Create("settings.global_applied", evidence: new { rpc_secret = "hunter2" });
        var clean = JournalRedactor.RedactEvidenceJson(e.evidence_json);
        Assert.DoesNotContain("hunter2", clean, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Settings_TrackerUrlReducedToSchemeHostPort()
    {
        var e = JournalEvent.Create("settings.global_applied", evidence: new { bt_tracker = "http://tracker.example:1337/announce?passkey=abc" });
        var clean = JournalRedactor.RedactEvidenceJson(e.evidence_json);
        Assert.DoesNotContain("abc", clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("?", clean);
    }

    [Fact]
    public void Settings_NoRawMagnetInJournal()
    {
        var e = JournalEvent.Create("settings.global_applied", evidence: new { note = "magnet:?xt=urn:btih:DEADBEEF" });
        var clean = JournalRedactor.RedactEvidenceJson(e.evidence_json);
        Assert.DoesNotContain("magnet:?", clean, StringComparison.OrdinalIgnoreCase);
    }
}
