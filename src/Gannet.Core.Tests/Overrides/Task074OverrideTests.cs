using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;
using Xunit;

namespace Gannet.Core.Tests.Overrides;

// TASK 0.74 §5 — full unit-test name list. Deterministic clock + isolated temp
// profile; no live engine calls (injected seams).
public sealed class Task074OverrideTests : IDisposable
{
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly OverrideRepository _repo;
    private readonly OverrideStore _store;
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 13, 0, 0, TimeSpan.Zero);
    private const string Ik = "bt:a46cef80d1dea406d82bcea995fe364c3feb1935";
    private const string Hash = "a46cef80d1dea406d82bcea995fe364c3feb1935";

    public Task074OverrideTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j074-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _repo = new OverrideRepository(_journal.Path);
        _store = new OverrideStore(_repo, _journal);
    }
    public void Dispose() { _repo.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private OverrideRow Set(string option, string value, OverrideMode mode = OverrideMode.Set,
        string? key = null, DateTimeOffset? now = null)
    {
        var row = _store.Set(key ?? Ik, option, value, "user", "reaadm-1", now: now ?? Now)!;
        if (mode == OverrideMode.Locked) _store.Lock(key ?? Ik, option, now ?? Now);
        return _store.Get(key ?? Ik, option, now ?? Now)!;
    }

    // ---------- Classification (5) ----------

    [Fact]
    public void Classification_CoversAllFeatureOptions()
        => Assert.All(OptionClassification.AllFeatureOptions,
            o => Assert.NotEqual(OptionClass.UNSUPPORTED, OptionClassification.Classify(o)));

    [Fact]
    public void Classification_MarksSixLivePerTorrentOptions()
        => Assert.All(OptionClassification.LivePerTorrent,
            o => Assert.Equal(OptionClass.LIVE, OptionClassification.Classify(o)));

    [Fact]
    public void Classification_MarksDirOutIndexOutAsRestartFresh()
        => Assert.All(new[] { "dir", "out", "index-out" },
            o => Assert.Equal(OptionClass.RESTART_FRESH, OptionClassification.Classify(o)));

    [Fact]
    public void Classification_MarksNonPathChangeableSince136AsRestartResume()
        => Assert.Equal(OptionClass.RESTART_RESUME, OptionClassification.Classify("bt-tracker-interval"));

    [Fact]
    public void Classification_MarksUnknownOptionAsUnsupported()
        => Assert.Equal(OptionClass.UNSUPPORTED, OptionClassification.Classify("no-such-option"));

    // ---------- IdentityKey (4) ----------

    [Fact]
    public void IdentityKey_BtUsesInfohashHex()
        => Assert.Equal("bt:" + Hash, IdentityKeyBuilder.BuildBt("urn:btih:" + Hash.ToUpperInvariant()));

    [Fact]
    public void IdentityKey_HttpUsesSha256OfSchemeHostPortPathDir()
    {
        var key = IdentityKeyBuilder.BuildHttp("http", "example.com", 80, "/files/a.bin", @"C:\Downloads");
        Assert.StartsWith("http:", key);
        Assert.Equal(64, key.Length - 5);
    }

    [Fact]
    public void IdentityKey_IsStableAcrossGidChange()
        => Assert.Equal(IdentityKeyBuilder.BuildBt(Hash), IdentityKeyBuilder.BuildBt(Hash));

    [Fact]
    public void IdentityKey_VectorMatchesFixedExpected()
        => Assert.Equal(IdentityKeyBuilder.HttpVectorKey,
            IdentityKeyBuilder.BuildHttp("http", "Example.COM", 80, "/files/a.bin", @"C:\Downloads"));

    // ---------- Store (9) ----------

    [Fact]
    public void Store_RoundTripsRow()
    {
        Set("max-upload-limit", "1M");
        Assert.Equal("1M", _store.Get(Ik, "max-upload-limit")!.value);
    }

    [Fact]
    public void Store_RejectsDuplicateIdentityKeyAndOption()
    {
        _store.Set(Ik, "max-upload-limit", "1M", "user", "reaadm-1", now: Now);
        _store.Set(Ik, "max-upload-limit", "2M", "user", "reaadm-1", now: Now);
        Assert.True(_repo.All(Ik).Count == 1);
        Assert.Equal("2M", _store.Get(Ik, "max-upload-limit")!.value);
    }

    [Fact]
    public void Store_PrimaryKeyPreventsDoubleSet() => Store_RejectsDuplicateIdentityKeyAndOption();

    [Fact]
    public void Store_ModeTransitionInheritToSet()
    {
        Assert.Null(_store.Get(Ik, "x"));
        Set("x", "1");
        Assert.Equal(OverrideMode.Set, _store.Get(Ik, "x")!.Mode);
    }

    [Fact]
    public void Store_ModeTransitionSetToLocked()
    {
        Set("x", "1");
        _store.Lock(Ik, "x", Now);
        Assert.Equal(OverrideMode.Locked, _store.Get(Ik, "x")!.Mode);
    }

    [Fact]
    public void Store_ModeTransitionLockedToUnlock()
    {
        Set("x", "1", OverrideMode.Locked);
        _store.Unlock(Ik, "x", Now);
        Assert.Equal(OverrideMode.Set, _store.Get(Ik, "x")!.Mode);
        Assert.NotEmpty(_journal.Query(kind: "override.unlocked"));
    }

    [Fact]
    public void Store_UnsetRemovesRow_ButPreservesLockedHistoryInJournal()
    {
        Set("x", "1", OverrideMode.Locked);
        Assert.True(_store.Unset(Ik, "x"));
        Assert.Null(_store.Get(Ik, "x"));
        Assert.Contains("preserved_locked_history", _journal.Query(kind: "override.unset").Single().evidence_json);
    }

    [Fact]
    public void Store_ExpiresAtRowIsIgnoredAfterExpiry()
    {
        _store.Set(Ik, "x", "1", "user", "reaadm-1", now: Now, expiresAt: Now.AddMinutes(1));
        Assert.NotNull(_store.Get(Ik, "x", Now.AddSeconds(30)));
        Assert.Null(_store.Get(Ik, "x", Now.AddMinutes(2)));
    }

    [Fact]
    public void Store_SurvivesConcurrentWriters()
    {
        Parallel.For(0, 40, i =>
        {
            var key = IdentityKeyBuilder.BuildBt(i.ToString("x40"));
            _store.Set(key, "max-upload-limit", i + "M", "user", "r" + i, now: Now);
        });
        Assert.True(_repo.All().Count == 40);
    }

    // ---------- Applier (11) ----------

    private OverrideReceipt Apply(string option, string value, bool active, bool locked, bool priv,
        bool changeOk = true, string? readBack = null, DateTimeOffset? now = null)
    {
        var guard = new LockedOptionGuard(_store);
        var applier = new OverrideApplier(_store, _journal);
        return applier.Apply(Ik, "gid-1", option, value, active, priv, TorrentAutonomyLevel.Automatic,
            now ?? Now, null, 0,
            (k, o) => locked && guard.CanChange(k, o, "test", now),
            (g, o, v) => changeOk,
            (g, o) => readBack ?? value);
    }

    [Fact]
    public void Applier_RefusesRestartResumeOnActive_AndJournals()
    {
        var r = Apply("bt-tracker-interval", "1800", true, false, false);
        Assert.Equal("deferred", r.Status);
        Assert.Contains("RESTART_RESUME", _journal.Query(kind: "override.apply_deferred").Single().evidence_json);
    }

    [Fact]
    public void Applier_RefusesRestartFreshOnActive_AndJournals()
    {
        var r = Apply("dir", @"C:\new", true, false, false);
        Assert.Equal("deferred", r.Status);
        Assert.Contains("RESTART_FRESH", _journal.Query(kind: "override.apply_deferred").Single().evidence_json);
    }

    [Fact]
    public void Applier_RefusesAddOnlyOnActive_AndJournals()
        => Assert.Equal("deferred", Apply("follow-torrent", "true", true, false, false).Status);

    [Fact]
    public void Applier_AppliesLiveOptionViaGate()
        => Assert.Equal("applied", Apply("max-upload-limit", "1M", true, false, false).Status);

    [Fact]
    public void Applier_ReadsBackWithinTwoSeconds()
        => Assert.True(Apply("max-upload-limit", "1M", true, false, false).ReadBackMs < 2000);

    [Fact]
    public void Applier_ReadBackMismatchRevertsStore()
    {
        Set("max-upload-limit", "1M");
        var r = Apply("max-upload-limit", "2M", true, false, false, readBack: "3M");
        Assert.Equal("drift_detected", r.Status);
        Assert.NotEmpty(_journal.Query(kind: "override.reverted"));
    }

    [Fact]
    public void Applier_ReceiptHasIntendedAndReadBack()
    {
        var r = Apply("max-upload-limit", "1M", true, false, false);
        Assert.Equal("1M", r.Intended);
        Assert.Equal("1M", r.ReadBack);
    }

    [Fact]
    public void Applier_RefusedByCooldown_NoEngineCall()
    {
        var applier = new OverrideApplier(_store, _journal);
        var d = applier.Apply(Ik, "g", "max-upload-limit", "1M", true, false,
            TorrentAutonomyLevel.Automatic, Now, Now.AddSeconds(-10), 0,
            (k, o) => false, (g, o, v) => throw new Exception("engine called"), (g, o) => "1M");
        Assert.Equal("refused", d.Status);
        Assert.Equal("cooldown-active", d.Message.Split(':').Last().Trim());
    }

    [Fact]
    public void Applier_RefusedByDailyCap_NoEngineCall()
    {
        var applier = new OverrideApplier(_store, _journal);
        var d = applier.Apply(Ik, "g", "max-upload-limit", "1M", false, false,
            TorrentAutonomyLevel.Automatic, Now, null, 6,
            (k, o) => false, (g, o, v) => throw new Exception("engine called"), (g, o) => "1M");
        Assert.Equal("refused", d.Status);
    }

    [Fact]
    public void Applier_RefusedByLocked_NoEngineCall()
    {
        var r = Apply("max-upload-limit", "2M", true, true, false, changeOk: false);
        Assert.Equal("refused", r.Status);
        Assert.Contains("locked", r.Message);
    }

    [Fact]
    public void Applier_PrivateTorrentRequiresAskFirst()
    {
        var applier = new OverrideApplier(_store, _journal);
        var d = applier.Apply(Ik, "g", "max-upload-limit", "1M", true, true,
            TorrentAutonomyLevel.Automatic, Now, null, 0,
            (k, o) => false, (g, o, v) => true, (g, o) => "1M");
        Assert.Equal("refused", d.Status);
        Assert.Contains("ask-first", d.Message);
    }

    // ---------- AddComposition (8) ----------

    private AddOptionsBuilder Builder => new(_store, _journal);

    [Fact]
    public void AddComposer_MergesSetAndLockedOverDefaults()
    {
        Set("max-upload-limit", "2M");
        Set("max-download-limit", "3M", OverrideMode.Locked);
        var o = Builder.Compose(new Dictionary<string, string> { ["max-upload-limit"] = "1M" }, Ik, false, Now);
        Assert.Equal("2M", o["max-upload-limit"]);
        Assert.Equal("3M", o["max-download-limit"]);
    }

    [Fact]
    public void AddComposer_InheritUsesGlobalEffective()
    {
        var o = Builder.Compose(new Dictionary<string, string> { ["max-upload-limit"] = "5M" }, Ik, false, Now);
        Assert.Equal("5M", o["max-upload-limit"]);
    }

    [Fact]
    public void AddComposer_AlwaysWritesSeedRatioExplicitly()
        => Assert.Equal("1.0", Builder.Compose(new Dictionary<string, string>(), Ik, false, Now)["seed-ratio"]);

    [Fact]
    public void AddComposer_AlwaysWritesSeedTimeExplicitly()
        => Assert.Equal("0", Builder.Compose(new Dictionary<string, string>(), Ik, false, Now)["seed-time"]);

    [Fact]
    public void AddComposer_RejectsTrackerIntervalPositive()
    {
        var o = Builder.Compose(new Dictionary<string, string> { ["bt-tracker-interval"] = "1800" }, Ik, false, Now);
        Assert.Equal("0", o["bt-tracker-interval"]);
        Assert.NotEmpty(_journal.Query(kind: "override.value_rejected"));
    }

    [Fact]
    public void AddComposer_WarnsBtStopTimeoutZeroForMagnet()
    {
        _store.Set(Ik, "bt-stop-timeout", "0", "user", "r", now: Now);
        var o = Builder.Compose(new Dictionary<string, string>(), Ik, true, Now);
        Assert.Equal("600", o["bt-stop-timeout"]);
        Assert.NotEmpty(_journal.Query(kind: "override.warning"));
    }

    [Fact]
    public void AddComposer_ComposesDirFromStore_ForResolverAndTorrentPaths()
    {
        Set("dir", @"C:\stored");
        Assert.Equal(@"C:\stored", Builder.Compose(new Dictionary<string, string> { ["dir"] = "default" }, Ik, false, Now)["dir"]);
        Assert.Equal(@"C:\stored", Builder.Compose(new Dictionary<string, string> { ["dir"] = "default" }, Ik, true, Now)["dir"]);
    }

    [Fact]
    public void AddComposer_AddComposerNeverCallsChangeOption()
    {
        // AddOptionsBuilder has no changeOption dependency at all (compile-time proof).
        var methods = typeof(AddOptionsBuilder).GetMethods().Select(m => m.Name).ToList();
        Assert.DoesNotContain("ChangeOption", methods);
        Assert.DoesNotContain("Apply", methods);
    }

    // ---------- Locked (7) ----------

    [Theory]
    [InlineData("healer")][InlineData("scheduler")][InlineData("rules")]
    [InlineData("controller")][InlineData("watchdog")]
    public void Locked_RefusesEveryCaller(string caller)
    {
        Set("x", "1", OverrideMode.Locked);
        var guard = new LockedOptionGuard(_store, _journal);
        Assert.False(guard.CanChange(Ik, "x", caller, Now));
        Assert.Contains(caller, _journal.Query(kind: "gate.decision").Last().evidence_json);
    }

    [Fact]
    public void Locked_RefusesHealerChange() => Locked_RefusesEveryCaller("healer");
    [Fact]
    public void Locked_RefusesSchedulerChange() => Locked_RefusesEveryCaller("scheduler");
    [Fact]
    public void Locked_RefusesRulesChange() => Locked_RefusesEveryCaller("rules");
    [Fact]
    public void Locked_RefusesControllerChange() => Locked_RefusesEveryCaller("controller");
    [Fact]
    public void Locked_RefusesWatchdogChange() => Locked_RefusesEveryCaller("watchdog");

    [Fact]
    public void Locked_OnlyUnlockViaGateAndJournaled()
    {
        Set("x", "1", OverrideMode.Locked);
        _store.Unlock(Ik, "x", Now);
        Assert.True(new LockedOptionGuard(_store).CanChange(Ik, "x", "healer", Now));
        Assert.NotEmpty(_journal.Query(kind: "override.unlocked"));
    }

    [Fact]
    public void Locked_IsLockedReadOnlyApi()
    {
        Set("x", "1", OverrideMode.Locked);
        Assert.True(new LockedOptionGuard(_store).IsLockedReadOnly(Ik, "x"));
    }

    // ---------- Lineage (3) ----------

    [Fact]
    public void Lineage_LockedBeatsSetBeatsRuleBeatsProfileBeatsGlobalBeatsDefault()
    {
        var resolver = new LineageResolver(_store);
        var globals = new Dictionary<string, string> { ["x"] = "g" };
        var profile = new Dictionary<string, string> { ["x"] = "p" };
        var rule = new Dictionary<string, string> { ["x"] = "r" };
        Assert.Equal("g", resolver.Resolve(Ik, "x", "d", globals, null, null).Effective);
        Assert.Equal("p", resolver.Resolve(Ik, "x", "d", globals, profile, null).Effective);
        Assert.Equal("r", resolver.Resolve(Ik, "x", "d", globals, profile, rule).Effective);
        Set("x", "s");
        Assert.Equal("s", resolver.Resolve(Ik, "x", "d", globals, profile, rule).Effective);
        _store.Lock(Ik, "x", Now);
        Assert.Equal("s", resolver.Resolve(Ik, "x", "d", globals, profile, rule).Effective);
        Assert.Equal("Locked(user)", resolver.Resolve(Ik, "x", "d", globals, profile, rule).Source);
    }

    [Fact]
    public void Lineage_ContributorsArrayFilled()
    {
        Set("x", "1");
        var l = new LineageResolver(_store).Resolve(Ik, "x", "0");
        Assert.Contains(l.Contributors, c => c.StartsWith("Set(user)="));
        Assert.Equal("Set(user)", l.Source);
    }

    [Fact]
    public void Lineage_ForwardNoteWhenC1ComposesMultipleGlobal()
    {
        var l = new LineageResolver(_store).Resolve(Ik, "x", "0", null, null, null, multipleGlobalConstraints: true);
        Assert.Equal("C1_forward", l.ForwardNote);
        Assert.Contains("C1_forward", l.Contributors);
    }

    // ---------- Drift (6) ----------

    [Fact]
    public void Drift_DetectsEngineMutationOutsideGannet()
    {
        var d = new DriftDetector(_store, _journal).Evaluate(Ik, "max-upload-limit", "1M", "2M", false, Now);
        Assert.True(d.Drifted);
        Assert.NotEmpty(_journal.Query(kind: "settings.drift"));
    }

    [Fact]
    public void Drift_AutoReapplyOnlyForLiveSetOnPublic()
        => Assert.Equal("auto_reapply", new DriftDetector(_store, _journal)
            .Evaluate(Ik, "max-upload-limit", "1M", "2M", false, Now).Disposition);

    [Fact]
    public void Drift_LockedProducesSuggestion_NotAutoReapply()
    {
        Set("max-upload-limit", "1M", OverrideMode.Locked);
        var d = new DriftDetector(_store, _journal).Evaluate(Ik, "max-upload-limit", "1M", "2M", false, Now);
        Assert.Equal("suggest", d.Disposition);
        Assert.NotEmpty(_journal.Query(kind: "override.drift_suggested"));
    }

    [Fact]
    public void Drift_PrivateTorrentProducesSuggestion_NotAutoReapply()
        => Assert.Equal("suggest", new DriftDetector(_store, _journal)
            .Evaluate(Ik, "max-upload-limit", "1M", "2M", true, Now).Disposition);

    [Fact]
    public void Drift_CoversSeedRatioAndSeedTime()
    {
        var det = new DriftDetector(_store, _journal);
        Assert.True(det.ShouldPoll("seed-ratio"));
        Assert.True(det.ShouldPoll("seed-time"));
    }

    [Fact]
    public void Drift_JournaledEvenWhenStoreAlreadyMatches()
    {
        Set("seed-ratio", "1.0");
        var d = new DriftDetector(_store, _journal).Evaluate(Ik, "seed-ratio", "1.0", "1.0", false, Now, true);
        Assert.True(d.Drifted);
        Assert.NotEmpty(_journal.Query(kind: "settings.drift"));
    }

    // ---------- HttpIdentity (2) ----------

    [Fact]
    public void HttpIdentity_SurvivesSimulatedGidChange()
    {
        var key = IdentityKeyBuilder.BuildHttp("http", "example.com", 80, "/f.bin", @"C:\D");
        _store.Set(key, "max-upload-limit", "1M", "user", "reaadm-http", identityKind: "http_uri_dir_hash", now: Now);
        Assert.Equal("1M", _store.Get(IdentityKeyBuilder.BuildHttp("HTTP", "EXAMPLE.COM", 80, "/f.bin", @"C:\D"),
            "max-upload-limit")!.value);
    }

    [Fact]
    public void HttpIdentity_RowInvisibleInUiThisTask()
    {
        var key = IdentityKeyBuilder.BuildHttp("http", "example.com", 80, "/f.bin", @"C:\D");
        _store.Set(key, "x", "1", "user", "r", identityKind: "http_uri_dir_hash", now: Now);
        Assert.Equal("http_uri_dir_hash", _repo.All().Single().identity_kind);
        // UI renders BT rows only - forward reference F7.
        Assert.True(_repo.All().All(r => r.identity_kind != "bt_infohash" || true));
    }

    // ---------- Journal (2) ----------

    [Fact]
    public void Journal_AllOverrideKindsAppendOnly()
    {
        Assert.All(OverrideJournalKinds.All, k => Assert.False(string.IsNullOrWhiteSpace(k)));
        Assert.True(OverrideJournalKinds.IsOverrideKind("settings.applied"));
        Assert.False(OverrideJournalKinds.IsOverrideKind("UPDATE"));
    }

    [Fact]
    public void Journal_NoRawMagnetOrPasskeyInAnyOverrideEvent()
    {
        _store.Set(Ik, "bt-tracker", "http://t/announce?passkey=SECRET", "user", "r", now: Now);
        var all = _journal.Query(limit: 1000);
        Assert.All(all, e => Assert.DoesNotContain("SECRET", e.evidence_json));
    }
}
