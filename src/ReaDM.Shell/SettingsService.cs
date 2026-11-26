using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using ReaDM.Core.Engine;
using ReaDM.Core.Caps;
using ReaDM.Core.Rules;
using ReaDM.Core.Watchdog;
using ReaDM.Core.Balance;
using ReaDM.Core.Health;
using ReaDM.Core.Journal;
using ReaDM.Core.DvrRecorder;
using ReaDM.Core.Overrides;
using ReaDM.Core.Seeding;
using ReaDM.Core.Settings;

namespace ReaDM.Shell;

// TASK 0.78 (F7): Shell host for the global settings surface. Owns the
// SettingsStore and the Core appliers, binding them to the real SharedAria2Engine.
// Every mutation is journaled and gated by TorrentActionGatePolicy in Core.
public sealed class SettingsService : IDisposable
{
    private readonly TorrentJournal _journal;
    private readonly SettingsStore _store;
    private readonly GlobalApplier _global;
    private readonly RestartFreshRouter _restartFresh;
    private readonly RestartResumeApplier _restartResume;
    private readonly BatchApplyService _batch;
    private readonly SnapshotService _snapshots;
    private readonly ApplyMarkerService _marker;
    private readonly TryForAWhile _try;
    private readonly ProfileRecoveryService _profileRecovery;
    private readonly SwitchHysteresis _hysteresis;
    // TASK 0.82 Q-82-07: production G2 chain — EffectiveCapsChanged -> C1 debounce ->
    // CapApplyService (shared Gate) -> F7 GlobalApplier -> engine, with read-back.
    private readonly Debouncer _capsDebouncer;
    private readonly CapApplyService _capApply;
    private readonly object _capsApplyLock = new();
    private readonly System.Threading.Timer _capsApplyTimer;

    public SettingsService()
    {
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        _store = new SettingsStore(Path.Combine(ProfileRoot.Root, "settings.db"));
        _store.Open();
        Profiles = new ProfileStore(Path.Combine(ProfileRoot.Root, "profiles.db"));
        Profiles.Open();
        _global = new GlobalApplier(_store, _journal);
        _restartFresh = new RestartFreshRouter(_store, _journal);
        _restartResume = new RestartResumeApplier(_journal);
        _batch = new BatchApplyService(_journal);
        _snapshots = new SnapshotService(_store, _journal);
        _marker = new ApplyMarkerService(_store, _journal);
        _try = new TryForAWhile(_store, _journal);
        _profileRecovery = new ProfileRecoveryService(Path.Combine(ProfileRoot.Root, "profile-recovery.db"), _journal);
        _hysteresis = new SwitchHysteresis(Path.Combine(ProfileRoot.Root, "profile-hysteresis.db"));
        SeedGoals = new SeedGoalStore(Path.Combine(ProfileRoot.Root, "seed_goals.db"));
        SeedGoals.Open();
        RatioLedger = new RatioLedger(Path.Combine(ProfileRoot.Root, "ratio_ledger.db"));
        RatioLedger.Open();
        SeedControl = new SeedController(_journal);

        CapsStore = new CapResolverStore(Path.Combine(ProfileRoot.Root, "caps.db"));
        CapsStore.Open();
        CapsReconciler = new CapReconciler(CapsStore, _journal);
        CapsResolver = new CapResolver(_journal);
        CapsResolver.Register(new UserExplicitCapProvider(_store));
        CapsResolver.Register(new ProfileCapContributorProvider(new ProfileService(Profiles)));

        // TASK 0.82 (F19): scheduler engine + C1 MEDIUM contributor. Inert by default
        // (empty store, disabled). Enabled only via a test-mode env hook or an explicit
        // user action, so production behavior is unchanged.
        SchedulerStore = new ReaDM.Core.Scheduling.ScheduleStore(Path.Combine(ProfileRoot.Root, "schedule.json"), _journal);
        SchedulerTimeZone = TimeZoneInfo.Local;
        var schedContributor = new ReaDM.Core.Scheduling.SchedulerCapContributor();
        Scheduler = new ReaDM.Core.Scheduling.ScheduleEngine(
            SchedulerStore, schedContributor, _journal, SchedulerTimeZone, () => DateTimeOffset.UtcNow);
        CapsResolver.Register(schedContributor);
        var schedHook = Environment.GetEnvironmentVariable("READM_TEST_SCHEDULER_ENABLE");
        if (ProfileRoot.TestModeEnabled && string.Equals(schedHook, "1", StringComparison.Ordinal))
            Scheduler.Enabled = true;

        // Q-82-07 / Q-82-12: wire the resolver -> engine apply chain. The 1s driver lets
        // C1's 5s stability debounce settle. Gating is by UseCapResolver (the resolver
        // apply-path flag), NOT by Scheduler.Enabled: with UseCapResolver=true (default)
        // F9 skips direct apply, so user HARD / profile MEDIUM caps must still reach the
        // engine even when the scheduler contribution is disabled.
        _capsDebouncer = new Debouncer(() => DateTimeOffset.UtcNow, _journal);
        _capApply = new CapApplyService(_store, CapsStore, _journal);
        CapsResolver.EffectiveCapsChanged += OnEffectiveCapsChanged;
        _capsApplyTimer = new System.Threading.Timer(
            _ => TickResolvedCaps(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        // TASK 0.83 (F18): rules engine host. Inert by default (RulesFeatureFlags.UseRules=false).
        // Registers its MEDIUM contributor into C1; the same production apply chain carries
        // its cap contribution. No new apply path (G2).
        Rules = new RulesService(ProfileRoot.Root, _journal, CapsResolver);

        // TASK 0.84 (F25 / B13 / GOV-83-03): the watchdog's SHIPPED composition root.
        // Registers its SOFT contributor into the live C1 resolver and subscribes to
        // the existing refresh cadence via IResourceSnapshotSource — no new timer/RPC.
        Watchdog = new WatchdogHost(ProfileRoot.Root, _journal, CapsResolver);
        // E-84-07: drive the watchdog from the REAL background engine poll loop,
        // not a UI DispatcherTimer (which can stop while the engine runs on).
        DownloadManager.EnginePollHook = conns => Watchdog.OnEnginePollObserved(conns,
            SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null,
            DateTimeOffset.UtcNow);

        // TASK 0.85 (F4 / B10 / GOV-83-03): Swarm Balance Controller shipped root.
        // Narrow keys only (numSeeders/connections/uploadSpeed/downloadSpeed);
        // zero new RPC, no getPeers, no bitfield; driven from the real engine poll.
        Balance = new BalanceHost(ProfileRoot.Root, _journal, CapsResolver);
        DownloadManager.BalancePollHook = obs => Balance.OnEnginePoll(obs, DateTimeOffset.UtcNow);

        // TASK 0.86 (F12 / B9 / GOV-83-03): read-only Health Score shipped root.
        // Narrow keys only, zero background RPC, no C1/Gate/engine writes.
        Health = new HealthHost(ProfileRoot.Root, _journal);
        DownloadManager.HealthPollHook = obs => Health.OnEnginePoll(obs, DateTimeOffset.UtcNow);

        // TASK 0.87 (F6 / B10 / GOV-83-03): Gate-routed per-torrent piece-priority
        // shipped root. NO C1 contributor, no Gate bypass, no engine write here.
        // Publishes Gate-approved applies to the shipped DownloadManager hook,
        // which persists the option and reconnects the single row (restart-scope).
        Piece = new PiecePriorityHost(ProfileRoot.Root, _journal);
        Piece.TorrentInfoProvider = gid => DownloadManager.PiecePriorityInfoHook?.Invoke(gid) ?? (null, false);
        Piece.ApplyPublished += (_, r) =>
        {
            if (!r.Applied || string.IsNullOrEmpty(r.PrioritizeValue)) return;
            var gid = r.TorrentId;
            var value = r.PrioritizeValue;
            var reason = r.GateReason;
            _ = System.Threading.Tasks.Task.Run(() =>
                DownloadManager.PiecePriorityHook?.Invoke(gid, value, reason));
        };

        // TASK 0.88 (F2 / B10 / GOV-83-03): swarm-recovery shipped root. NO C1
        // contributor, no Gate bypass, no engine write here. Stall detection
        // rides the existing narrow-key poll; publishes Gate-approved additive
        // tracker substitution to the shipped DownloadManager hook.
        Swarm = new SwarmRecoveryHost(ProfileRoot.Root, _journal);
        DownloadManager.SwarmPollHook = obs => Swarm.OnEnginePoll(obs, DateTimeOffset.UtcNow);
        Swarm.RecoveryPublished += (_, r) =>
        {
            if (!r.Applied || r.Action != ReaDM.Core.SwarmRecovery.RecoveryAction.SubstituteTrackers) return;
            var gid = r.TorrentId;
            var list = r.TrackerList;
            var reason = r.GateReason;
            _ = System.Threading.Tasks.Task.Run(() =>
                DownloadManager.SwarmRecoveryHook?.Invoke(gid, list, reason));
        };

        // TASK 0.89 (F23 / B11 / GOV-83-03): VPN guard shipped root. NO C1
        // contributor, no Gate bypass, no engine write here. Adapter monitoring
        // is event-driven; Gate-approved actions go to the shipped hook.
        Vpn = new VpnGuardHost(ProfileRoot.Root, _journal);

        // TASK 0.90 (F24 / B12 / GOV-83-03): scanner shipped root. NO C1
        // contributor, no Gate bypass, no file deletion here. Subscribes to the
        // existing RowFinished completion edge; AD-90-05 legacy supersession.
        Scanner = new ScannerHost(ProfileRoot.Root, _journal);
        DownloadManager.ScannerQuarantineDirectory = string.IsNullOrWhiteSpace(Scanner.Config.QuarantineDirectory)
            ? Path.Combine(ProfileRoot.Root, "Quarantine")
            : Scanner.Config.QuarantineDirectory;

        // TASK 0.91 (F13 / B10 / GOV-83-03): variant picker shipped root. UI
        // integration only — no C1, no Gate, no engine write, no pipeline
        // mutation. Invoked from the File Info flow before AddDownloadAsync.
        Picker = new VariantPickerHost(ProfileRoot.Root, _journal);

        // TASK 0.92 (F14 / PANEL-AUDIO-EXTRACT): direct-audio quick-action
        // shipped root. UI integration only — no C1, no Gate, no new muxer/probe
        // or download path, no engine flag. Publishes user intent on a static
        // edge that MainWindow consumes via the shipped AddDownloadAsync.
        AudioExtract = new AudioExtractHost(ProfileRoot.Root, _journal);

        // TASK 0.93 (F15 / PANEL-DVR): one-shot HLS playlist snapshot DVR
        // shipped root. UI integration only — no C1, no Gate, no new muxer/probe
        // or download path, no playlist refresh/polling loop. Publishes user
        // intent on a static edge that MainWindow consumes via the shipped
        // AddDownloadAsync HLS path.
        Dvr = new DvrHost(ProfileRoot.Root, _journal);

        // TASK 0.94 (F22 / PANEL-GRABBER): bounded, user-initiated Site Grabber
        // UI integration shipped root. UI integration only — no C1, no Gate, no
        // new crawler engine/muxer/probe/download path, no polling loop. Drives
        // the shipped GrabberCrawler through the static edge MainWindow consumes.
        GrabberUi = new GrabberUiHost(ProfileRoot.Root, _journal);

        // TASK 0.95 (F17 / PANEL-TOOLBAR): additive responsive-toolbar UI
        // integration shipped root. UI integration only — no C1, no Gate, no new
        // layout engine, no MainWindow.xaml structural rewrite, no new theme
        // engine, no polling loop, no rebind of existing AutomationIds (AT-13).
        // Records WPF SizeChanged/DpiChanged events + user density intent; the
        // shipped MainWindow path drives the real toolbar layout.
        ToolbarResponsive = new ToolbarResponsiveHost(ProfileRoot.Root, _journal);

        // TASK 0.96 (F26 / PANEL-SPEED-GRAPH): additive event-driven speed sampler
        // composition root. UI integration only — no C1, no Gate, no new engine,
        // no timer/polling loop, no charting engine, no MainWindow.xaml rewrite,
        // no rebind of existing AutomationIds (AT-13). Samples ride the shipped
        // DownloadRow.PropertyChanged("SpeedText") event wired in MainWindow.
        SpeedGraph = new SpeedGraphHost(ProfileRoot.Root, _journal);

        // TASK 0.97 (F27 / PANEL-TOAST): additive in-app toast preference layer.
        // UI integration only — no C1, no Gate, no Engine write, no native OS
        // toast API/framework, no polling loop, no rebind of existing AutomationIds
        // (AT-13). Gates the shipped ShowToast and hooks the pre-existing guarded
        // CompletionActionDispatcher deliver edge.
        ToastPreferences = new ToastPreferencesHost(ProfileRoot.Root, _journal);

        // TASK 0.98 (F28 / PANEL-SOAK): additive final-soak composition root.
        // UI/validation integration only — no C1 contributor, no Gate, no new
        // engine, no polling loop, no native OS toast, no rebind of existing
        // AutomationIds (AT-13). Thin host over the frozen Core SoakStore/
        // SoakService; state confined to the active (disposable in evidence)
        // profile root. Inert on normal launches — no work is done on construct.
        Soak = new SoakHost(ProfileRoot.Root, _journal);

        // TASK 0.99 (F29 / PANEL-NATIVE-TOAST): opt-in native OS toast composition
        // root. AD-F29-04 direct inbox WinRT. Default OFF => zero AUMID/COM/HKCU
        // side effects and byte-identical in-app ShowToast behavior. Native toasts,
        // when enabled, are ALONGSIDE (never instead of) the in-app path (AD-F29-02).
        NativeToast = new NativeToastHost(ProfileRoot.Root, _journal);
    }

    // Q-82-07 / Q-82-12: production G2 path. Never throws into the host. Gated by
    // UseCapResolver (the resolver apply-path flag), independent of Scheduler.Enabled:
    // the scheduler gates only its own contribution, never the resolver's apply path.
    // Gate + read-back are inside CapApplyService.
    private void OnEffectiveCapsChanged(object? sender, EffectiveCaps effective) => TickResolvedCaps();

    private void TickResolvedCaps()
    {
        try
        {
            if (!ResolverFeatureFlags.UseCapResolver) return;
            var effective = CapsResolver.GetEffectiveCaps();
            ApplyResolvedCap("max-overall-upload-limit", effective.MaxOverallUploadLimit.Value);
            ApplyResolvedCap("max-overall-download-limit", effective.MaxOverallDownloadLimit.Value);
            ApplyResolvedCap("max-concurrent-downloads", effective.MaxConcurrentDownloads.Value);
        }
        catch { /* a background tick must never fault the host */ }
    }

    private void ApplyResolvedCap(string option, long value)
    {
        lock (_capsApplyLock)
        {
            if (!_capsDebouncer.ShouldEmitAfterStability(option, value)) return;
            var receipt = _capApply.Apply(option, value, "resolver", DateTimeOffset.UtcNow,
                ChangeResolvedGlobal, GetResolvedGlobal);
            _capsDebouncer.MarkApplied(option, value);
        }
    }

    private bool ChangeResolvedGlobal(string option, string value)
    {
        try
        {
            var e = SharedAria2Engine.TryGet();
            if (e is null) return false;
            e.ChangeGlobalOptionAsync(new Dictionary<string, string> { [option] = value })
                .GetAwaiter().GetResult();
            return true;
        }
        catch { return false; }
    }

    private string? GetResolvedGlobal(string option)
    {
        try
        {
            var e = SharedAria2Engine.TryGet();
            if (e is null) return null;
            var map = e.GetGlobalOptionAsync().GetAwaiter().GetResult() as JsonObject;
            return map is not null && map.TryGetPropertyValue(option, out var n) && n is not null
                ? n.GetValue<string>() : null;
        }
        catch { return null; }
    }

    // R1: read back every global option on open. Missing key = unset (null).
    public IReadOnlyList<GlobalSettingRow> ReadBackAll()
    {
        var engine = SharedAria2Engine.TryGet();
        JsonObject? map = null;
        if (engine is not null)
        {
            try { map = engine.GetGlobalOptionAsync().GetAwaiter().GetResult() as JsonObject; }
            catch { }
        }
        var now = DateTimeOffset.UtcNow;
        var rows = new List<GlobalSettingRow>(128);
        var keys = map is not null ? map.Select(k => k.Key) : OptionClassification.AllGlobalOptions;
        foreach (var key in keys)
        {
            string? value = null;
            if (map is not null && map.TryGetPropertyValue(key, out var n) && n is not null)
                value = n.GetValue<string>();
            var src = _store.GetGlobal(key)?.Source ?? SettingSource.Default;
            rows.Add(new GlobalSettingRow(key, value, src, now));
        }
        _journal.Append(JournalEvent.Create("settings.capability", evidence: new {
            engine_version = engine?.GetVersionAsync().GetAwaiter().GetResult().Version ?? "unknown",
            live_global_confirmed = true, option_count = rows.Count }));
        return rows;
    }

    // R2: LIVE global apply through the only changeGlobalOption caller.
    public SettingApplyReceipt ApplyLive(string option, string value)
    {
        var now = DateTimeOffset.UtcNow;
        return _global.Apply(option, value, TorrentAutonomyLevel.Automatic, false, now,
            _store.GetGlobal("__meta:last_live_utc")?.ReadBackAt, 0,
            (o, v) =>
            {
                var e = SharedAria2Engine.TryGet(); if (e is null) return false;
                try { e.ChangeGlobalOptionAsync(new Dictionary<string, string> { [o] = v }).GetAwaiter().GetResult(); return true; }
                catch { return false; }
            },
            o =>
            {
                var e = SharedAria2Engine.TryGet(); if (e is null) return null;
                try
                {
                    var map = e.GetGlobalOptionAsync().GetAwaiter().GetResult() as JsonObject;
                    return map is not null && map.TryGetPropertyValue(o, out var n) && n is not null ? n.GetValue<string>() : null;
                }
                catch { return null; }
            });
    }

    // R4: path option routing (never applied to active).
    public SettingApplyReceipt RoutePath(string option, string value, bool isActive)
        => _restartFresh.Route(option, value, isActive, DateTimeOffset.UtcNow);

    public TryStateRow SetTryForAWhile(string key, string scope, string? original, string temp, string applier, int minutes)
        => _try.Set(key, scope, original, temp, applier, DateTimeOffset.UtcNow, minutes);

    public int RevertExpiredTryOnStartup()
        => _try.RevertExpired(row =>
        {
            var e = SharedAria2Engine.TryGet(); if (e is null) return false;
            try
            {
                var opt = row.Key.Contains(':') ? row.Key[(row.Key.IndexOf(':') + 1)..] : row.Key;
                e.ChangeGlobalOptionAsync(new Dictionary<string, string> { [opt] = row.OriginalValue ?? "" }).GetAwaiter().GetResult();
                return true;
            }
            catch { return false; }
        }, DateTimeOffset.UtcNow, recovered: true);

    public IReadOnlyList<string> AllGlobalKeys => OptionClassification.AllGlobalOptions;
    public ApplyMarker? CurrentMarker => _store.ReadMarker();

    // TASK 0.79 (F9): profile store + switch stack.
    public ProfileStore Profiles { get; }
    public SettingsStore Settings => _store;
    public TorrentJournal Journal => _journal;
    public ProfileRecoveryService ProfileRecovery => _profileRecovery;

    // TASK 0.80 (F21): seeding goal / ratio / control services.
    public SeedGoalStore SeedGoals { get; }
    public RatioLedger RatioLedger { get; }
    public SeedController SeedControl { get; }

    // TASK 0.81 (C1): effective-cap resolver, persistence and reconciler.
    public CapResolver CapsResolver { get; }
    public CapResolverStore CapsStore { get; }
    public CapReconciler CapsReconciler { get; }
    public ReaDM.Core.Scheduling.ScheduleEngine Scheduler { get; }
    public ReaDM.Core.Scheduling.ScheduleStore SchedulerStore { get; }
    public TimeZoneInfo SchedulerTimeZone { get; }
    public RulesService Rules { get; }
    public WatchdogHost Watchdog { get; }
    public BalanceHost Balance { get; }
    public HealthHost Health { get; }
    public PiecePriorityHost Piece { get; }
    public SwarmRecoveryHost Swarm { get; }
    public VpnGuardHost Vpn { get; }
    public ScannerHost Scanner { get; }
    public VariantPickerHost Picker { get; }
    public AudioExtractHost AudioExtract { get; }
    public DvrHost Dvr { get; }
    public GrabberUiHost GrabberUi { get; }
    // TASK 0.95 (F17): additive responsive-toolbar UI integration shipped root.
    public ToolbarResponsiveHost ToolbarResponsive { get; }
    // TASK 0.96 (F26): additive event-driven speed-graph sampler shipped root.
    public SpeedGraphHost SpeedGraph { get; }
    // TASK 0.97 (F27): additive in-app toast preference layer shipped root.
    public ToastPreferencesHost ToastPreferences { get; }
    // TASK 0.98 (F28): bounded final system-soak shipped root (validation only).
    public SoakHost Soak { get; }

    public NativeToastHost NativeToast { get; }

    // TASK 0.80 (F21): real-engine seeding seams for the F16 panel.
    public bool SeedPause(string gid)
    {
        var e = SharedAria2Engine.TryGet(); if (e is null) return false;
        try { e.PauseAsync(gid).GetAwaiter().GetResult(); return true; } catch { return false; }
    }
    public bool SeedResume(string gid)
    {
        var e = SharedAria2Engine.TryGet(); if (e is null) return false;
        try { e.UnpauseAsync(gid).GetAwaiter().GetResult(); return true; } catch { return false; }
    }
    public bool SeedStop(string gid)
    {
        var e = SharedAria2Engine.TryGet(); if (e is null) return false;
        try { e.RemoveAsync(gid).GetAwaiter().GetResult(); return true; } catch { return false; }
    }

    // DP-79-12: converge any interrupted profile switch persisted from a prior
    // process (kill -9). Called once from MainWindow on startup.
    public string RecoverProfilesAtStartup()
    {
        var now = DateTimeOffset.UtcNow;
        var o = _profileRecovery.RecoverOnStart(
            id => _snapshots.Revert(id, (opt, val) =>
            {
                var e = SharedAria2Engine.TryGet(); if (e is null) return false;
                try
                {
                    e.ChangeGlobalOptionAsync(new Dictionary<string, string> { [opt] = val ?? "" })
                        .GetAwaiter().GetResult();
                    return true;
                }
                catch { return false; }
            }, now, "profile_crash_recovery") > 0,
            id => Profiles.SetActive(id, now), now);
        return o.Action + ":" + o.Phase;
    }

    // DP-79-02/03/04/10: switch through F7's appliers and F8's precedence.
    public ProfileSwitchResult SwitchProfile(string toId)
    {
        var now = DateTimeOffset.UtcNow;
        var to = Profiles.Get(toId) ?? throw new ArgumentException("unknown profile id", nameof(toId));
        var from = Profiles.Get(Profiles.ActiveId()) ?? to;

        using var ovr = new OverrideRepository(Path.Combine(ProfileRoot.Root, "overrides.db"));
        var ostore = new OverrideStore(ovr, _journal);
        bool IsLockedOrSet(string key, string option)
        {
            var row = ostore.Get("__profile__", option);
            return row is not null && row.Mode != OverrideMode.Inherit;
        }

        var ctx = new ProfileSwitcher.SwitchContext(from, to, IsLockedOrSet,
            new HashSet<string>(), new HashSet<string>(), 0, now,
            _store.GetGlobal("__meta:last_live_utc")?.ReadBackAt, 0, false,
            TorrentAutonomyLevel.Automatic);

        bool Change(string o, string v)
        {
            var e = SharedAria2Engine.TryGet(); if (e is null) return false;
            try { e.ChangeGlobalOptionAsync(new Dictionary<string, string> { [o] = v }).GetAwaiter().GetResult(); return true; }
            catch { return false; }
        }
        string? Get(string o)
        {
            var e = SharedAria2Engine.TryGet(); if (e is null) return null;
            try
            {
                var map = e.GetGlobalOptionAsync().GetAwaiter().GetResult() as JsonObject;
                return map is not null && map.TryGetPropertyValue(o, out var n) && n is not null ? n.GetValue<string>() : null;
            }
            catch { return null; }
        }

        // RESTART-RESUME is not auto-restarted from here; built-ins are LIVE/ADD-ONLY.
        static bool Resume(string g, string o, string v, out string? rb, out bool rok)
        { rb = null; rok = false; return false; }

        return new ProfileSwitcher(_journal).Switch(ctx, _store, Profiles, _snapshots, _marker,
            _hysteresis, _profileRecovery, Change, Get, Resume,
            (k, v) => true);
    }

    public void Dispose()
    {
        CapsResolver.EffectiveCapsChanged -= OnEffectiveCapsChanged;
        _capsApplyTimer.Dispose();
        Dvr.Dispose();
        GrabberUi.Dispose();
        ToolbarResponsive.Dispose();
        SpeedGraph.Dispose();
        ToastPreferences.Dispose();
        Soak.Dispose();
        NativeToast.Dispose();
        AudioExtract.Dispose();
        _store.Dispose(); Profiles.Dispose(); SeedGoals.Dispose(); RatioLedger.Dispose(); CapsStore.Dispose(); _journal.Dispose();
    }
}
