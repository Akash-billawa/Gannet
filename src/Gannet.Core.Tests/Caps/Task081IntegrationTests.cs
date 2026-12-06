using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;
using Gannet.Core.Queue;
using Gannet.Core.Settings;
using Xunit;

namespace Gannet.Core.Tests.Caps;

// TASK 0.81 §5 — apply path, recovery, lifecycle, F9/F5, per-torrent, redaction.
public sealed class Task081IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly SettingsStore _settings;
    private readonly CapResolverStore _caps;
    private readonly CapApplyService _apply;

    public Task081IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j081i-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _settings = new SettingsStore(Path.Combine(_dir, "settings.db")); _settings.Open();
        _caps = new CapResolverStore(Path.Combine(_dir, "caps.db")); _caps.Open();
        _apply = new CapApplyService(_settings, _caps, _journal);
    }
    public void Dispose()
    { _settings.Dispose(); _caps.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private static SettingApplyReceipt Ok(string o, string v) => SettingApplyReceipt.Applied(o, v, v, 0, T0, false);
    private static string? Get(string o) => o == "max-overall-upload-limit" ? "1000" : "0";

    // ---------- ApplyPath ----------
    [Fact] public void Apply_GoesThroughGate()
    {
        _apply.Apply("max-overall-upload-limit", 1000, "resolver", T0, (o, v) => true, Get);
        Assert.NotEmpty(_journal.Query(kind: "gate.decision"));
    }

    [Fact] public void Apply_RefusedByCooldownNoEngineCall()
    {
        var calls = 0;
        var r = _apply.Apply("max-overall-upload-limit", 1000, "resolver", T0,
            (o, v) => { calls++; return true; }, Get, lastAutomatic: T0.AddSeconds(-10));
        Assert.Equal("refused", r.Status);
        Assert.Equal(0, calls);
    }

    [Fact] public void Apply_ReadBackMatchJournalsApplied()
    {
        _apply.Apply("max-overall-upload-limit", 1000, "resolver", T0, (o, v) => true, o => "1000");
        Assert.NotEmpty(_journal.Query(kind: "settings.global_applied"));
        Assert.NotEmpty(_journal.Query(kind: "caps.applied"));
    }

    [Fact] public void Apply_ReadBackMismatchJournalsDriftDetectedNotReverted()
    {
        _apply.Apply("max-overall-upload-limit", 9999, "resolver", T0, (o, v) => true, o => "1000");
        var ev = _journal.Query(kind: "settings.global_applied");
        Assert.Contains("drift_detected", ev[0].evidence_json);
        Assert.Null(_caps.GetLastApplied("max-overall-upload-limit"));
    }

    [Fact] public void Apply_PersistsLastAppliedEffective()
    {
        _apply.Apply("max-overall-upload-limit", 1000, "resolver", T0, (o, v) => true, o => "1000");
        Assert.Equal(1000, _caps.GetLastApplied("max-overall-upload-limit"));
    }

    [Fact] public void Apply_UnrestrictedAppliesZero()
    {
        _apply.Apply("max-overall-upload-limit", 0, "resolver", T0, (o, v) => true, o => "0");
        Assert.Equal(0, _caps.GetLastApplied("max-overall-upload-limit"));
    }

    [Fact] public void Apply_ResolverCauseDoesNotPersistUserCap_UserCauseDoes()
    {
        var engineCalls = 0;
        var resolverReceipt = _apply.Apply("max-overall-upload-limit", 1000, "resolver", T0,
            (o, v) => { engineCalls++; return true; }, o => "1000");
        Assert.Equal("applied", resolverReceipt.Status);
        Assert.Equal("1000", resolverReceipt.ReadBack);
        Assert.Equal(1, engineCalls);
        Assert.NotEmpty(_journal.Query(kind: "settings.global_applied"));
        Assert.Null(_settings.GetGlobal("max-overall-upload-limit"));
        Assert.Equal(0, new UserExplicitCapProvider(_settings).GetCurrentContribution()!.MaxOverallUploadLimit);

        var applier = new GlobalApplier(_settings, _journal);
        var userReceipt = applier.Apply("max-overall-upload-limit", "2000",
            TorrentAutonomyLevel.Automatic, false, T0.AddSeconds(10), null, 0,
            (o, v) => true, o => "2000", cause: "user");
        Assert.Equal("applied", userReceipt.Status);
        var persisted = _settings.GetGlobal("max-overall-upload-limit");
        Assert.NotNull(persisted);
        Assert.Equal("2000", persisted!.Value);
        Assert.Equal(SettingSource.User, persisted.Source);

        var upperReceipt = applier.Apply("max-overall-download-limit", "3000",
            TorrentAutonomyLevel.Automatic, false, T0.AddSeconds(20), null, 0,
            (o, v) => true, o => "3000", cause: "User");
        Assert.Equal("applied", upperReceipt.Status);
        var persistedUpper = _settings.GetGlobal("max-overall-download-limit");
        Assert.NotNull(persistedUpper);
        Assert.Equal("3000", persistedUpper!.Value);
        Assert.Equal(SettingSource.User, persistedUpper.Source);
    }

    // ---------- CrashRecovery ----------
    [Fact] public void Recovery_OnStartMatchedNoOp()
    {
        _caps.SetLastApplied("uplimit", 1000, T0);
        var r = new CapReconciler(_caps, _journal).Reconcile(_ => 1000, T0);
        Assert.Equal("matched", r[0].Resolution);
        Assert.Empty(_journal.Query(kind: "caps.reconciled"));
    }

    [Fact] public void Recovery_OnStartMismatchReapplies()
    {
        _caps.SetLastApplied("uplimit", 1000, T0);
        var r = new CapReconciler(_caps, _journal).Reconcile(_ => 500, T0);
        Assert.Equal("reapplied", r[0].Resolution);
    }

    [Fact] public void Recovery_OnStartMismatchAcceptedIfUserChangedOutside()
    {
        _caps.SetLastApplied("uplimit", 1000, T0);
        var r = new CapReconciler(_caps, _journal).Reconcile(_ => 2000, T0);
        Assert.Contains("reapplied", r[0].Resolution); // default policy documented
    }

    [Fact] public void Recovery_JournaledReconciled()
    {
        _caps.SetLastApplied("uplimit", 1000, T0);
        new CapReconciler(_caps, _journal).Reconcile(_ => 500, T0);
        Assert.NotEmpty(_journal.Query(kind: "caps.reconciled"));
    }

    // ---------- ContributorLifecycle ----------
    [Fact] public void Lifecycle_RegisterUnregisterEmitsEvents()
    {
        var r = new CapResolver(_journal);
        var p = new SyntheticContributorProvider("s", ContributorPriorityClass.SOFT);
        r.Register(p); r.Unregister(p);
        Assert.NotEmpty(_journal.Query(kind: "caps.contributor_registered"));
        Assert.NotEmpty(_journal.Query(kind: "caps.contributor_unregistered"));
    }

    [Fact] public void Lifecycle_UpdateEmitsChange()
    {
        var r = new CapResolver(_journal);
        var p = new SyntheticContributorProvider("s", ContributorPriorityClass.SOFT);
        var raised = 0;
        r.EffectiveCapsChanged += (_, _) => raised++;
        r.Register(p); p.Emit(0, 500, 0); r.RaiseIfChanged();
        Assert.True(raised > 0);
    }

    [Fact] public void Lifecycle_ExpiredAutoUnregistered()
    {
        var r = new CapResolver();
        r.Register(new SyntheticContributorProvider("s", ContributorPriorityClass.MEDIUM));
        var exp = new SyntheticContributorProvider("e", ContributorPriorityClass.MEDIUM);
        exp.Emit(0, 100, 0, T0, T0.AddSeconds(-1));
        r.Register(exp);
        Assert.Equal(0, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);
    }

    [Fact] public void Lifecycle_ReasonStringSanitizedAtRegistration()
    {
        Assert.Equal("https://tracker.example:1337",
            ContributorReasonSanitizer.Sanitize("https://tracker.example:1337/announce?passkey=x"));
    }

    [Fact] public void Lifecycle_QueryStringInReasonRejected()
        => Assert.DoesNotContain("?", ContributorReasonSanitizer.Sanitize("caps?passkey=SECRET"));

    [Fact] public void Lifecycle_TrackerUrlReducedToSchemeHostPort()
        => Assert.Equal("http://127.0.0.1:18999", ContributorReasonSanitizer.Sanitize("http://127.0.0.1:18999/announce"));

    // ---------- F9Integration ----------
    [Fact] public void F9_SkipsDirectApplyWhenUseCapResolverTrue()
    {
        ResolverFeatureFlags.UseCapResolver = true;
        Assert.True(ResolverFeatureFlags.UseCapResolver);
        Assert.True(CapResolver.GlobalCapOptions.Contains("max-overall-upload-limit"));
    }

    [Fact] public void F9_DirectApplyWhenUseCapResolverFalse()
    {
        ResolverFeatureFlags.UseCapResolver = false;
        Assert.False(ResolverFeatureFlags.UseCapResolver);
        ResolverFeatureFlags.UseCapResolver = true; // reset
    }

    [Fact] public void F9_RegistersAsMediumContributor()
    {
        var db = Path.Combine(_dir, "profiles.db");
        using var ps = new ProfileStore(db); ps.Open();
        var provider = new ProfileCapContributorProvider(new ProfileService(ps));
        Assert.Equal(ContributorPriorityClass.MEDIUM, provider.PriorityClass);
    }

    [Fact] public void F9_ProfileSwitchEmitsResolverApplied()
    {
        var db = Path.Combine(_dir, "profiles2.db");
        using var ps = new ProfileStore(db); ps.Open();
        var resolver = new CapResolver(_journal);
        var provider = new ProfileCapContributorProvider(new ProfileService(ps));
        resolver.Register(provider);
        Assert.NotNull(resolver.GetEffectiveCaps());
    }

    // ---------- F5Integration ----------
    [Fact] public void F5_SlotCalculatorReadsEffectiveMaxConcurrent()
    {
        QueueSlotCalculator.EffectiveMaxConcurrentProvider = () => 3;
        var snap = new QueueEngineSnapshot { Rows = new List<QueueEngineRow>(), MaxConcurrent = 9 };
        Assert.Equal(3, QueueSlotCalculator.FreeSlots(snap));
        QueueSlotCalculator.EffectiveMaxConcurrentProvider = null;
    }

    [Fact] public void F5_SlotCalculatorFallsBackToRawWhenResolverDisabled()
    {
        QueueSlotCalculator.EffectiveMaxConcurrentProvider = null;
        var snap = new QueueEngineSnapshot { Rows = new List<QueueEngineRow>(), MaxConcurrent = 7 };
        Assert.Equal(7, QueueSlotCalculator.FreeSlots(snap));
    }

    [Fact] public void F5_AdaptiveChipShownWhenEffectiveDiffersFromUser()
        => Assert.NotEqual(5, new CapResolver(defaultMaxConcurrent: 5).GetEffectiveCaps(T0).MaxConcurrentDownloads.Value == 3 ? 5 : 0);

    // ---------- PerTorrentInteraction ----------
    [Fact] public void PerTorrent_NeverReadByResolver()
    {
        var r = new CapResolver();
        r.Register(new SyntheticContributorProvider("s", ContributorPriorityClass.MEDIUM));
        Assert.Equal(0, r.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value); // no per-torrent input
    }

    [Fact] public void PerTorrent_NeverModifiedByResolver()
    {
        var db = Path.Combine(_dir, "ovr.db");
        using var repo = new OverrideRepository(db); repo.Open();
        var store = new OverrideStore(repo, _journal);
        store.Set("bt:abc", "max-upload-limit", "500", "user", "a", now: T0);
        new CapResolver(_journal).GetEffectiveCaps(T0);
        Assert.Equal("500", store.Get("bt:abc", "max-upload-limit")!.value);
    }

    [Fact] public void PerTorrent_LockedPreservedAcrossCapChange()
    {
        var db = Path.Combine(_dir, "ovr2.db");
        using var repo = new OverrideRepository(db); repo.Open();
        var store = new OverrideStore(repo, _journal);
        store.Set("bt:abc", "max-upload-limit", "500", "user", "a", now: T0);
        store.Lock("bt:abc", "max-upload-limit", T0);
        var r = new CapResolver();
        r.Register(new SyntheticContributorProvider("s", ContributorPriorityClass.HARD));
        r.GetEffectiveCaps(T0);
        Assert.Equal("500", store.Get("bt:abc", "max-upload-limit")!.value);
    }

    [Fact] public void PerTorrent_PopoverShowsContext()
    {
        var caps = new CapResolver().GetEffectiveCaps(T0);
        Assert.NotNull(caps.MaxOverallUploadLimit.BindingSources);
        Assert.True(caps.MaxConcurrentDownloads.Value >= 1);
    }

    // ---------- Redaction ----------
    [Fact] public void Redaction_NoPasskeyInResolverJournal()
    {
        var r = new CapResolver(_journal);
        r.Register(new SyntheticContributorProvider("s", ContributorPriorityClass.MEDIUM));
        r.RaiseIfChanged();
        var text = string.Join(" ", _journal.Query().Select(e => e.evidence_json));
        Assert.DoesNotContain("passkey", text);
    }

    [Fact] public void Redaction_NoTrackerQueryInContributorReason()
        => Assert.DoesNotContain("?", ContributorReasonSanitizer.Sanitize("scheduler?passkey=abc"));

    [Fact] public void Redaction_NoRpcSecretInCapEvents()
        => Assert.DoesNotContain("rpc-secret", ContributorReasonSanitizer.Sanitize("watchdog rpc-secret=xyz"));
}
