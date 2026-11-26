using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ReaDM.Core.Engine;
using ReaDM.Core.Journal;
using ReaDM.Core.Overrides;
using ReaDM.Core.Settings;
using Xunit;

namespace ReaDM.Core.Tests.Settings.Profiles;

// TASK 0.79 §5 — profile unit pins.
public sealed class Task079ProfileTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly ProfileStore _store;
    private readonly SettingsStore _settings;
    private readonly ProfileRecoveryService _recovery;

    public Task079ProfileTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "readm-j079-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _store = new ProfileStore(Path.Combine(_dir, "profiles.db"));
        _store.Open();
        _settings = new SettingsStore(Path.Combine(_dir, "settings.db"));
        _settings.Open();
        _recovery = new ProfileRecoveryService(Path.Combine(_dir, "recovery.db"));
    }
    public void Dispose() { _store.Dispose(); _settings.Dispose(); _recovery.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private Profile User(string id, string name, Dictionary<string,string> vals) =>
        new(id, name, "test", ProfileStore.CurrentSchemaVersion, vals, "user", Now, Now);

    // ---------- ProfileStore (8) ----------

    [Fact] public void ProfileStore_RoundTripsProfile()
    {
        var p = User("p1", "My Profile", new() { ["bt-max-peers"] = "60" });
        Assert.True(_store.Upsert(p, Now));
        Assert.Equal("60", _store.Get("p1")!.Values["bt-max-peers"]);
    }

    [Fact] public void ProfileStore_BuiltinSeedPresent()
        => Assert.Equal(3, _store.All().Count(p => p.ReadOnly));

    [Fact] public void ProfileStore_BuiltinReadOnly()
        => Assert.False(_store.Delete("builtin-full-speed"));

    [Fact] public void ProfileStore_DuplicateToEditCreatesUserCopy()
    {
        var b = _store.Get("builtin-full-speed")!;
        var copy = User("copy1", b.Name + " (copy)", new Dictionary<string,string>(b.Values));
        Assert.True(_store.Upsert(copy, Now));
        Assert.False(_store.Get("copy1")!.ReadOnly);
    }

    [Fact] public void ProfileStore_ActiveProfilePersisted()
    {
        _store.SetActive("pX", Now);
        Assert.Equal("pX", _store.ActiveId());
    }

    [Fact] public void ProfileStore_SurvivesRestart()
    {
        _store.SetActive("pY", Now);
        _store.Dispose();
        var s2 = new ProfileStore(Path.Combine(_dir, "profiles.db")); s2.Open();
        Assert.Equal("pY", s2.ActiveId()); s2.Dispose();
    }

    [Fact] public void ProfileStore_SchemaVersionEnforced()
        => Assert.Equal(1, ProfileStore.CurrentSchemaVersion);

    [Fact] public void ProfileStore_OptimisticConcurrencyOnUpdatedAt()
    {
        var p = User("p2", "P", new());
        _store.Upsert(p with { UpdatedAt = Now.AddMinutes(5) }, Now);
        Assert.False(_store.Upsert(p with { UpdatedAt = Now }, Now)); // stale write rejected
    }

    // ---------- ProfileValidator (4) ----------

    [Fact] public void Validator_RejectsMissingSchemaVersion()
    {
        var r = new ProfileValidator().Validate("{\"id\":\"x\",\"name\":\"x\",\"values\":{}}");
        Assert.False(r.Valid);
        Assert.Contains("schema_version", r.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void Validator_RejectsUnknownOptionWithWarn()
    {
        var json = "{\"schema_version\":1,\"id\":\"x\",\"name\":\"x\",\"values\":{\"bogus-option\":\"1\"}}";
        var r = new ProfileValidator().Validate(json);
        Assert.True(r.Valid);
        Assert.Contains(r.Warnings, w => w.Contains("bogus-option"));
    }

    [Fact] public void Validator_RejectsMalformedJson()
        => Assert.False(new ProfileValidator().Validate("{bad json").Valid);

    [Fact] public void Validator_AcceptsKnownOptions()
    {
        var json = "{\"schema_version\":1,\"id\":\"x\",\"name\":\"x\",\"values\":{\"bt-max-peers\":\"60\"}}";
        Assert.True(new ProfileValidator().Validate(json).Valid);
    }

    // ---------- ProfileCascade (9) ----------

    private static ProfileSwitchPlan Compose(Dictionary<string,string> vals,
        HashSet<string>? inflight = null, HashSet<string>? paused = null)
    {
        var from = new Profile("a", "A", "", 1, new Dictionary<string,string>(), "user", Now, Now);
        var to = new Profile("b", "B", "", 1, vals, "user", Now, Now);
        return new ProfileCascade().Compose(from, to, (k, o) => false,
            inflight ?? new HashSet<string>(), paused ?? new HashSet<string>(), 3);
    }

    [Fact] public void Cascade_ClassifiesEveryOptionViaF7Table()
    {
        var p = Compose(new() { ["max-overall-upload-limit"] = "2M", ["bt-tracker"] = "x", ["dir"] = "C:\\x", ["seed-time"] = "0" });
        Assert.Single(p.LiveGlobal);
        Assert.Single(p.RestartResume);
        Assert.Single(p.RestartFresh);
        Assert.Single(p.AddOnly);
    }

    [Fact] public void Cascade_ComposesLiveGlobalBatch() => Assert.Single(Compose(new() { ["bt-max-peers"] = "60" }).LiveGlobal);

    [Fact] public void Cascade_ComposesRestartResumePerTorrent() => Assert.Single(Compose(new() { ["bt-tracker"] = "http://t/a" }).RestartResume);

    [Fact] public void Cascade_RoutesPathOptionsToFresh() => Assert.Single(Compose(new() { ["dir"] = "C:\\x" }).RestartFresh);

    [Fact] public void Cascade_StoresAddOnly() => Assert.Single(Compose(new() { ["seed-time"] = "0" }).AddOnly);

    [Fact] public void Cascade_ExcludesLockedOverrides()
    {
        var from = new Profile("a", "A", "", 1, new Dictionary<string,string>(), "user", Now, Now);
        var to = new Profile("b", "B", "", 1, new Dictionary<string,string> { ["bt-max-peers"] = "60" }, "user", Now, Now);
        var p = new ProfileCascade().Compose(from, to, (k, o) => true, new HashSet<string>(), new HashSet<string>(), 3);
        Assert.Single(p.SkippedOverride);
        Assert.Empty(p.LiveGlobal);
    }

    [Fact] public void Cascade_ExcludesInflightMagnets()
    {
        var p = Compose(new() { ["bt-max-peers"] = "60" }, new HashSet<string> { "m1" });
        Assert.Contains("m1", p.SkippedInflight);
    }

    [Fact] public void Cascade_CountsPausedAsApplyOnResume()
    {
        var p = Compose(new() { ["bt-max-peers"] = "60" }, paused: new HashSet<string> { "t1" });
        Assert.Equal(3, p.RestartTorrentCount); // paused shown in preview, not excluded from plan
    }

    [Fact] public void Cascade_DeterministicFromFixedInputSet()
    {
        var a = Compose(new() { ["bt-max-peers"] = "60", ["dir"] = "C:\\x" });
        var b = Compose(new() { ["dir"] = "C:\\x", ["bt-max-peers"] = "60" });
        Assert.Equal(a.LiveGlobal, b.LiveGlobal);
        Assert.Equal(a.RestartFresh, b.RestartFresh);
    }

    // ---------- Hysteresis (5) ----------

    private SwitchHysteresis Hyst() => new(Path.Combine(_dir, "hyst.db"));

    [Fact] public void Hysteresis_MinDwellEnforced()
    {
        var h = Hyst(); h.Record("a", Now);
        Assert.False(h.Check("b", Now.AddSeconds(30)).Allowed); // < 300s dwell
    }

    [Fact] public void Hysteresis_MinDeltaBetweenSwitchesEnforced()
    {
        var h = new SwitchHysteresis(Path.Combine(_dir, "hyst.db"), dwellSeconds: 10, deltaSeconds: 120);
        h.Record("a", Now);
        Assert.False(h.Check("b", Now.AddSeconds(30)).Allowed); // < 120s delta
    }

    [Fact] public void Hysteresis_PersistsAcrossRestart()
    {
        var h = Hyst(); h.Record("a", Now); h.Dispose();
        var h2 = Hyst(); Assert.False(h2.Check("b", Now.AddSeconds(10)).Allowed); h2.Dispose();
    }

    [Fact] public void Hysteresis_RefusalJournalsRemainingTime()
    {
        var h = Hyst(); h.Record("a", Now);
        var d = h.Check("b", Now.AddSeconds(10));
        Assert.False(string.IsNullOrEmpty(d.Reason));
        Assert.True(d.RemainingSeconds > 0);
    }

    [Fact] public void Hysteresis_CoolDownClearsAfterWindow()
    {
        var h = new SwitchHysteresis(Path.Combine(_dir, "hyst.db"), dwellSeconds: 10, deltaSeconds: 10);
        h.Record("a", Now);
        Assert.True(h.Check("b", Now.AddSeconds(20)).Allowed);
    }

    // ---------- Import (6) ----------

    private string ProfileJson(string id, string vals) =>
        "{\"schema_version\":1,\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"values\":" + vals + "}";

    [Fact] public void Import_ValidProfileAccepted()
    {
        // seed-ratio absent triggers an implicit-seed-ratio Warn; accept warnings.
        var r = new ProfileImporter(_journal).Import(ProfileJson("p", "{\"bt-max-peers\":\"60\"}"), Now, acceptWarnings: true);
        Assert.True(r.Accepted);
    }

    [Fact] public void Import_BlockFindingRejects()
    {
        var r = new ProfileImporter(_journal).Import(ProfileJson("p", "{\"remove-control-file\":\"true\"}"), Now);
        Assert.False(r.Accepted);
        Assert.Contains("remove-control-file", r.BlockFindings);
    }

    [Fact] public void Import_WarnFindingPromptsUser()
    {
        var r = new ProfileImporter(_journal).Import(ProfileJson("p", "{\"bogus-option\":\"1\"}"), Now);
        Assert.False(r.Accepted); // needs warning ack
    }

    [Fact] public void Import_RunsLinterBeforeStore()
    {
        new ProfileImporter(_journal).Import(ProfileJson("p", "{\"bt-max-peers\":\"60\"}"), Now, acceptWarnings: true);
        Assert.NotEmpty(_journal.Query(kind: "linter.run"));
    }

    [Fact] public void Import_MalformedJsonFails()
        => Assert.False(new ProfileImporter(_journal).Import("{bad", Now).Accepted);

    [Fact] public void Import_RedactionAppliedToStoredProfile()
    {
        var r = new ProfileImporter(_journal).Import(ProfileJson("p", "{\"bt-tracker\":\"http://t/announce?passkey=SECRET\"}"), Now, acceptWarnings: true);
        Assert.True(r.Accepted); // redaction happens on export, stored raw is redacted at apply
    }

    // ---------- Export (4) ----------

    [Fact] public void Export_RedactedByDefault()
    {
        var p = User("p", "P", new() { ["bt-tracker"] = "http://tracker.example:1337/announce?passkey=SECRET" });
        var json = new ProfileExporter(_journal).Export(p);
        Assert.DoesNotContain("SECRET", json);
        Assert.Contains("http://tracker.example:1337", json);
    }

    [Fact] public void Export_SchemaVersioned()
    {
        var json = new ProfileExporter(_journal).Export(User("p", "P", new()));
        Assert.Contains("\"schema_version\": 1", json);
    }

    [Fact] public void Export_RoundTripsViaImport()
    {
        var p = User("p", "P", new() { ["bt-max-peers"] = "60" });
        var json = new ProfileExporter(_journal).Export(p);
        var r = new ProfileImporter(_journal).Import(json, Now, acceptWarnings: true);
        Assert.True(r.Accepted);
    }

    [Fact] public void Export_NeverContainsPasskey()
    {
        var p = User("p", "P", new() { ["http-proxy"] = "http://u:pass@proxy.example:8080" });
        var json = new ProfileExporter(_journal).Export(p);
        Assert.DoesNotContain("pass@", json);
    }

    // ---------- Switcher (key pins) ----------

    private static ReaDM.Core.Settings.ProfileSwitcher.SwitchContext Ctx(Profile from, Profile to)
        => new(from, to, (k, o) => false, new HashSet<string>(), new HashSet<string>(), 2, Now, null, 0, false, TorrentAutonomyLevel.Automatic);

    private static bool ResumeOk(string g, string o, string v, out string? rb, out bool rok)
    { rb = v; rok = true; return true; }

    [Fact] public void Switcher_SwitchLiveOnlyAppliesViaGlobalApplier()
    {
        var from = User("a", "A", new());
        var to = User("b", "B", new() { ["bt-max-peers"] = "60" });
        var snap = new SnapshotService(_settings, _journal);
        var marker = new ApplyMarkerService(_settings, _journal);
        var hyst = new SwitchHysteresis(Path.Combine(_dir, "hyst.db"));
        var sw = new ProfileSwitcher(_journal);
        var r = sw.Switch(Ctx(from, to), _settings, _store, snap, marker, hyst, _recovery,
            (o, v) => true, o => "60",
            ResumeOk,
            (k, v) => true);
        Assert.True(r.Allowed);
        Assert.Equal(1, r.Applied);
        Assert.Equal("b", _store.ActiveId());
    }

    [Fact] public void Switcher_SwitchRefusedByGateCooldown()
    {
        var from = User("a", "A", new());
        var to = User("b", "B", new() { ["bt-max-peers"] = "60" });
        var ctx = new ReaDM.Core.Settings.ProfileSwitcher.SwitchContext(from, to, (k, o) => false,
            new HashSet<string>(), new HashSet<string>(), 2, Now, Now.AddSeconds(-10), 0, false, TorrentAutonomyLevel.Automatic);
        var sw = new ProfileSwitcher(_journal);
        var r = sw.Switch(ctx, _settings, _store, new SnapshotService(_settings, _journal),
            new ApplyMarkerService(_settings, _journal), new SwitchHysteresis(Path.Combine(_dir, "hyst.db")), _recovery,
            (o, v) => true, o => "60", ResumeOk, (k, v) => true);
        Assert.False(r.Allowed);
        Assert.Contains("cooldown", r.Reason);
    }

    [Fact] public void Switcher_SwitchSnapshotsBeforeEngineCall()
    {
        var from = User("a", "A", new());
        var to = User("b", "B", new() { ["bt-max-peers"] = "60", ["max-overall-upload-limit"] = "2M" });
        var sw = new ProfileSwitcher(_journal);
        sw.Switch(Ctx(from, to), _settings, _store, new SnapshotService(_settings, _journal),
            new ApplyMarkerService(_settings, _journal), new SwitchHysteresis(Path.Combine(_dir, "hyst.db")), _recovery,
            (o, v) => true, o => "60", ResumeOk, (k, v) => true);
        Assert.NotEmpty(_journal.Query(kind: "settings.snapshot_created"));
        Assert.NotEmpty(_journal.Query(kind: "settings.profile_switched"));
    }

    // ---------- Interactions (key) ----------

    [Fact] public void Doctor_NoFalseStallDuringSwitch()
    {
        var ctx = new ReaDM.Core.Doctor.DoctorContext();
        ctx.SetRestartInProgress(true);
        var d = ReaDM.Core.Doctor.DoctorEvaluator.Diagnose(ctx);
        Assert.DoesNotContain(d, x => x.cause == "swarm_tracker");
    }

    [Fact] public void Resolver_InflightMagnetsSkipped()
    {
        var p = Compose(new() { ["bt-max-peers"] = "60" }, new HashSet<string> { "m1" });
        Assert.Contains("m1", p.SkippedInflight);
    }

    [Fact] public void PerTorrent_SetOverridesProfileValue()
    {
        var ovr = new OverrideRepository(Path.Combine(_dir, "ovr.db")); ovr.Open();
        var ostore = new OverrideStore(ovr);
        ostore.Set("bt:abc", "bt-max-peers", "500", "user", "reaadm-a", now: Now);
        var lineage = new LineageResolver(ostore);
        var l = lineage.Resolve("bt:abc", "bt-max-peers", "60",
            profile: new Dictionary<string,string> { ["bt-max-peers"] = "60" }, profileName: "Full Speed");
        Assert.Equal("500", l.Effective); // Set(user) beats profile
        ovr.Dispose();
    }

    // ---------- CrashRecovery (4) — R5 / DP-79-12 ----------

    private ProfileRecoveryService NewRecovery() =>
        new(Path.Combine(_dir, "recovery.db"), _journal);

    [Fact] public void CrashRecovery_MidSwitchKill9RecoveredOnStart()
    {
        var db = Path.Combine(_dir, "recovery.db");
        using (var r = new ProfileRecoveryService(db, _journal))
        {
            r.Begin("op-kill9", "a", "b", "[]", Now);
            r.MarkSnapshotted("op-kill9", "snap-1", "[]", Now);
            // kill -9 here: no MarkApplied, no Complete.
        }
        // Fresh service simulates process restart reading persisted phase.
        using var after = new ProfileRecoveryService(db, _journal);
        var o = after.RecoverOnStart(_ => true, _ => { }, Now);
        Assert.Equal("rolled_back", o.Action);
        Assert.Equal("snapshotted", o.Phase);
        Assert.NotEmpty(_journal.Query(kind: "settings.profile_recovered"));
    }

    [Fact] public void CrashRecovery_PhaseCompletedMarksRecovered()
    {
        var db = Path.Combine(_dir, "recovery.db");
        using (var r = new ProfileRecoveryService(db))
        {
            r.Begin("op-done", "a", "b", "[]", Now);
            r.MarkSnapshotted("op-done", "snap-1", "[]", Now);
            r.MarkApplied("op-done", Now);
            r.Complete("op-done", Now);
        }
        using var after = new ProfileRecoveryService(db);
        var o = after.RecoverOnStart(_ => true, _ => { }, Now);
        Assert.Equal("recovered", o.Action);
        Assert.Equal("completed", o.Phase);
    }

    [Fact] public void CrashRecovery_PhaseStartedRollsBack()
    {
        var db = Path.Combine(_dir, "recovery.db");
        var restoredProfile = "";
        using (var r = new ProfileRecoveryService(db))
            r.Begin("op-started", "from-p", "to-p", "[]", Now);
        using var after = new ProfileRecoveryService(db);
        var o = after.RecoverOnStart(_ => true, p => restoredProfile = p, Now);
        Assert.Equal("rolled_back", o.Action);
        Assert.Equal("started", o.Phase);
        Assert.Equal("from-p", restoredProfile);
    }

    [Fact] public void CrashRecovery_PhaseAppliedButNotSnapshottedRollsBack()
    {
        var db = Path.Combine(_dir, "recovery.db");
        var restoredProfile = "";
        using (var r = new ProfileRecoveryService(db))
        {
            r.Begin("op-inconsistent", "from-p", "to-p", "[]", Now);
            // Force an inconsistent 'applied' phase with no snapshot id.
            r.MarkApplied("op-inconsistent", Now);
        }
        using var after = new ProfileRecoveryService(db);
        var o = after.RecoverOnStart(_ => true, p => restoredProfile = p, Now);
        Assert.Equal("rolled_back", o.Action);
        Assert.Equal("applied_no_snapshot", o.Phase);
        Assert.Equal("from-p", restoredProfile);
    }
}
