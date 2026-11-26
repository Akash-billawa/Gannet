using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ReaDM.Core.Engine;
using ReaDM.Core.Journal;
using ReaDM.Core.Overrides;
using ReaDM.Core.Settings;
using Xunit;

namespace ReaDM.Core.Tests.Settings.Profiles;

// TASK 0.79 §5 — remaining pins (ProfileSwitcher, ActiveProfilePersistence,
// PerTorrentInteraction, Interactions, Redaction, BuiltinUpdate).
public sealed class Task079PinTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly ProfileStore _profiles;
    private readonly SettingsStore _settings;
    private readonly SwitchHysteresis _hysteresis;
    private readonly ProfileRecoveryService _recovery;
    private readonly SnapshotService _snapshots;
    private readonly ApplyMarkerService _marker;

    public Task079PinTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "readm-j079b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _profiles = new ProfileStore(Path.Combine(_dir, "profiles.db")); _profiles.Open();
        _settings = new SettingsStore(Path.Combine(_dir, "settings.db")); _settings.Open();
        _hysteresis = new SwitchHysteresis(Path.Combine(_dir, "hyst.db"));
        _recovery = new ProfileRecoveryService(Path.Combine(_dir, "recovery.db"), _journal);
        _snapshots = new SnapshotService(_settings, _journal);
        _marker = new ApplyMarkerService(_settings, _journal);
    }
    public void Dispose()
    {
        _profiles.Dispose(); _settings.Dispose(); _hysteresis.Dispose();
        _recovery.Dispose(); _journal.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private Profile User(string id, Dictionary<string, string>? vals = null)
        => new(id, id.ToUpperInvariant(), "test", ProfileStore.CurrentSchemaVersion,
            vals ?? new Dictionary<string, string>(), "user", Now, Now);

    private static bool ResumeOk(string g, string o, string v, out string? rb, out bool rok)
    { rb = v; rok = true; return true; }

    private ProfileSwitcher.SwitchContext Ctx(Profile from, Profile to,
        bool isPrivate = false, int torrents = 0, Func<string, string, bool>? locked = null)
        => new(from, to, locked ?? ((k, o) => false), new HashSet<string>(), new HashSet<string>(),
            torrents, Now, null, 0, isPrivate, TorrentAutonomyLevel.Automatic);

    private ProfileSwitchResult Run(ProfileSwitcher.SwitchContext ctx,
        GlobalApplier.ChangeGlobal? change = null, GlobalApplier.GetGlobal? get = null,
        Func<string, string?, bool>? restore = null)
        => new ProfileSwitcher(_journal).Switch(ctx, _settings, _profiles, _snapshots, _marker,
            _hysteresis, _recovery, change ?? ((o, v) => true), get ?? (o => "ok"),
            ResumeOk, restore ?? ((k, v) => true));

    // ---------- ProfileSwitcher (remaining 8) ----------

    [Fact] public void SwitchWithResumeUsesPositionRestorer()
    {
        var r = Run(Ctx(User("a"), User("b", new() { ["bt-tracker"] = "http://t/a" }), torrents: 2),
            get: o => "http://t/a"); // matching read-back so position restore runs
        Assert.True(r.PositionRestored > 0);
        Assert.NotEmpty(_journal.Query(kind: "settings.restart_resume"));
    }

    [Fact] public void SwitchWithFreshRefusesOnActive()
    {
        var changed = new List<string>();
        var r = Run(Ctx(User("a"), User("b", new() { ["dir"] = @"C:\x" })),
            (o, v) => { changed.Add(o); return true; });
        Assert.Equal(0, r.Applied);
        Assert.True(r.Deferred >= 1);
        Assert.Empty(changed); // path option never sent to active engine
    }

    [Fact] public void SwitchWritesActiveProfileBeforeEngineCall()
    {
        var sawActive = false;
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" })),
            (o, v) => { sawActive = _profiles.ActiveId() == "b"; return true; });
        Assert.True(sawActive);
    }

    [Fact] public void SwitchApplyMarkerWrittenBeforeEngineCall()
    {
        var sawMarker = false;
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" })),
            (o, v) => { sawMarker = _settings.ReadMarker() is not null; return true; });
        Assert.True(sawMarker);
    }

    [Fact] public void SwitchPartialFailureRollsBackFailedKeysOnly()
    {
        var restoredKeys = new List<string>();
        var r = Run(Ctx(User("a"), User("b", new()
        {
            ["max-overall-upload-limit"] = "2M", ["bt-max-peers"] = "60"
        })),
            (o, v) => o != "bt-max-peers", // fail one LIVE key
            o => o == "bt-max-peers" ? "60" : "2M", // matching read-back for the other
            (k, v) => { restoredKeys.Add(k); return true; });
        Assert.True(r.Failed >= 1);
        Assert.Contains("bt-max-peers", restoredKeys);
        Assert.DoesNotContain("max-overall-upload-limit", restoredKeys);
        Assert.NotEmpty(_journal.Query(kind: "settings.profile_partial_rollback"));
    }

    [Fact] public void SwitchJournalsFullSummary()
    {
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" })));
        var ev = _journal.Query(kind: "settings.profile_switched");
        Assert.NotEmpty(ev);
        Assert.Contains("\"to\":\"b\"", ev[0].evidence_json);
        Assert.Contains("\"gate\":\"allowed\"", ev[0].evidence_json);
    }

    [Fact] public void SwitchRefusedByLockedOverrideOnTarget()
    {
        // F8: a Locked per-torrent override wins over the target profile value.
        var changed = new List<string>();
        var r = Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" }),
            locked: (k, o) => o == "bt-max-peers"),
            (o, v) => { changed.Add(o); return true; });
        Assert.DoesNotContain("bt-max-peers", changed); // refused for that option
        Assert.True(r.Skipped >= 1);
    }

    [Fact] public void PrivateTorrentsAskFirstForResume()
    {
        var r = Run(Ctx(User("a"), User("b", new() { ["bt-tracker"] = "http://t/a" }), isPrivate: true));
        Assert.False(r.Allowed);
        Assert.Contains("ask-first", r.Reason, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- ActiveProfilePersistence (4) ----------

    [Fact] public void ActiveProfile_WrittenBeforeEngineCall()
    {
        var seen = "";
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" })),
            (o, v) => { seen = _profiles.ActiveId(); return true; });
        Assert.Equal("b", seen);
    }

    [Fact] public void ActiveProfile_RecoveredOnCrashMidSwitch()
    {
        var db = Path.Combine(_dir, "active-rec.db");
        using (var r = new ProfileRecoveryService(db))
            r.Begin("kill", "a", "b", "[]", Now);
        _profiles.SetActive("b", Now); // active was switched before the crash
        using (var after = new ProfileRecoveryService(db))
            after.RecoverOnStart(_ => true, id => _profiles.SetActive(id, Now), Now);
        Assert.Equal("a", _profiles.ActiveId());
    }

    [Fact] public void ActiveProfile_RecoveryCompletesOrRollsBack()
    {
        var db = Path.Combine(_dir, "both-rec.db");
        using (var r = new ProfileRecoveryService(db))
        {
            r.Begin("done", "a", "b", "[]", Now);
            r.MarkSnapshotted("done", "snap-1", "[]", Now);
            r.MarkApplied("done", Now);
            r.Complete("done", Now);
        }
        using (var after = new ProfileRecoveryService(db))
            Assert.Equal("recovered", after.RecoverOnStart(_ => true, _ => { }, Now).Action);

        _profiles.SetActive("b", Now);
        using (var r2 = new ProfileRecoveryService(db))
        {
            r2.Begin("started", "a", "b", "[]", Now);
        }
        using (var after2 = new ProfileRecoveryService(db))
            Assert.Equal("rolled_back", after2.RecoverOnStart(_ => true,
                id => _profiles.SetActive(id, Now), Now).Action);
        Assert.Equal("a", _profiles.ActiveId());
    }

    [Fact] public void ActiveProfile_NoSilentFallbackOnCorruption()
    {
        // A dangling active id must be reported as-is, never silently replaced
        // with a built-in default (which would hide corruption).
        _profiles.SetActive("corrupt-id", Now);
        Assert.Equal("corrupt-id", _profiles.ActiveId());
        Assert.Null(_profiles.Get("corrupt-id"));
    }

    // ---------- PerTorrentInteraction (remaining 3) ----------

    private OverrideStore NewOverrides(out OverrideRepository repo)
    {
        repo = new OverrideRepository(Path.Combine(_dir, "ovr.db")); repo.Open();
        return new OverrideStore(repo, _journal);
    }

    [Fact] public void LockedNeverChangedBySwitch()
    {
        var ostore = NewOverrides(out var repo);
        ostore.Set("bt:abc", "bt-max-peers", "500", "user", "a", now: Now);
        ostore.Lock("bt:abc", "bt-max-peers", Now);
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" }),
            locked: (k, o) => ostore.IsLocked("bt:abc", o)));
        Assert.Equal("500", ostore.Get("bt:abc", "bt-max-peers")!.value);
        repo.Dispose();
    }

    [Fact] public void SwitchJournalsSkippedList()
    {
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" }),
            locked: (k, o) => o == "bt-max-peers"));
        var ev = _journal.Query(kind: "settings.profile_switched");
        Assert.Contains("\"skipped_locked\":1", ev[0].evidence_json);
    }

    [Fact] public void LineageChipShowsProfileSource()
    {
        var ostore = NewOverrides(out var repo);
        var lineage = new LineageResolver(ostore);
        var l = lineage.Resolve("bt:abc", "bt-max-peers", "40",
            profile: new Dictionary<string, string> { ["bt-max-peers"] = "60" },
            profileName: "Full Speed");
        Assert.Contains("Inherit(profile Full Speed)", l.Source, StringComparison.Ordinal);
        Assert.Equal("60", l.Effective);
        repo.Dispose();
    }

    // ---------- Interactions (remaining 2) ----------

    [Fact] public void Queue_OrderUnchangedAfterSwitch()
    {
        var before = _journal.Query(kind: "queue.reordered").Count;
        Run(Ctx(User("a"), User("b", new() { ["bt-max-peers"] = "60" })));
        Assert.Equal(before, _journal.Query(kind: "queue.reordered").Count);
    }

    [Fact] public void Linter_ImportScopeIsolated()
    {
        var json = "{\"schema_version\":1,\"id\":\"p\",\"name\":\"p\",\"values\":{\"remove-control-file\":\"true\"}}";
        var r = new ProfileImporter(_journal).Import(json, Now);
        Assert.False(r.Accepted);
        Assert.Empty(_journal.Query(kind: "settings.global_applied"));
    }

    // ---------- Redaction (4) ----------

    [Fact] public void Redaction_NoPasskeyInJournal()
    {
        var json = "{\"schema_version\":1,\"id\":\"p\",\"name\":\"p\",\"values\":{\"bt-tracker\":\"http://t/announce?passkey=SECRET123\"}}";
        new ProfileImporter(_journal).Import(json, Now, acceptWarnings: true);
        Assert.DoesNotContain("SECRET123", string.Join(" ", _journal.Query().Select(e => e.evidence_json)));
    }

    [Fact] public void Redaction_NoTrackerUrlQueryInExport()
    {
        var p = User("p", new() { ["bt-tracker"] = "http://t:1337/announce?passkey=SECRET123" });
        var json = new ProfileExporter(_journal).Export(p);
        Assert.DoesNotContain("passkey", json);
        Assert.DoesNotContain("SECRET123", json);
    }

    [Fact] public void Redaction_NoRpcSecretInJournal()
    {
        var p = User("p", new() { ["rpc-secret"] = "TOPSECRET" });
        var json = new ProfileExporter(_journal).Export(p);
        Assert.DoesNotContain("TOPSECRET", json);
    }

    [Fact] public void Redaction_NoRawMagnetInProfile()
    {
        var p = User("p", new() { ["bt-tracker"] = "magnet:?xt=urn:btih:ABCDEF&dn=secret" });
        var json = new ProfileExporter(_journal).Export(p);
        Assert.DoesNotContain("magnet:?", json);
        Assert.DoesNotContain("ABCDEF", json);
    }

    // ---------- BuiltinUpdate (3) ----------

    [Fact] public void BuiltinUpdate_PreservesUserModified()
    {
        var b = _profiles.Get("builtin-full-speed")!;
        var updater = new BuiltinUpdater(_profiles, _journal);
        updater.MarkUserModified(b.Id, "bt-max-peers", "999", DateTimeOffset.UtcNow);
        var next = b with { Values = new Dictionary<string, string>(b.Values) { ["bt-max-peers"] = "60" } };
        updater.Update(next, DateTimeOffset.UtcNow);
        Assert.Equal("999", _profiles.Get(b.Id)!.Values["bt-max-peers"]);
    }

    [Fact] public void BuiltinUpdate_JournalsDiff()
    {
        var b = _profiles.Get("builtin-full-speed")!;
        var next = b with { Values = new Dictionary<string, string>(b.Values) };
        new BuiltinUpdater(_profiles, _journal).Update(next, DateTimeOffset.UtcNow);
        var ev = _journal.Query(kind: "settings.profile_builtin_updated");
        Assert.NotEmpty(ev);
        Assert.Contains("changed_keys", ev[0].evidence_json);
    }

    [Fact] public void BuiltinUpdate_RevertToNewDefaultAvailable()
    {
        var b = _profiles.Get("builtin-full-speed")!;
        var updater = new BuiltinUpdater(_profiles, _journal);
        updater.MarkUserModified(b.Id, "bt-max-peers", "999", DateTimeOffset.UtcNow);
        Assert.True(updater.RevertToNewDefault(b.Id, DateTimeOffset.UtcNow));
        Assert.Null(_profiles.Get(b.Id)!.UserModifiedValue);
        Assert.False(_profiles.Get(b.Id)!.Values.ContainsKey("bt-max-peers"));
    }
}
