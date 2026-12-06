using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R3): orchestrates a profile switch as ONE Gate transaction.
// Reuses F7's appliers (never re-implements classification), F7's snapshot +
// apply marker, and F7's PositionRestorer seam via RestartResumeApplier. Hysteresis
// is checked first; active_profile is written before the first engine call.
public sealed class ProfileSwitcher
{
    public delegate bool ResumeOption(string gid, string option, string value, out string? readBack, out bool restoreOk);

    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate;
    private readonly ProfileCascade _cascade = new();

    public ProfileSwitcher(TorrentJournal journal, TorrentActionGatePolicy? gate = null)
    { _journal = journal; _gate = gate ?? new TorrentActionGatePolicy(); }

    public sealed record SwitchContext(
        Profile From, Profile To,
        Func<string, string, bool> IsLockedOrSet,
        IReadOnlySet<string> InflightMagnets,
        IReadOnlySet<string> PausedIds,
        int ActiveTorrentCount,
        DateTimeOffset Now,
        DateTimeOffset? LastAutomaticActionUtc,
        int AutomaticActionsToday,
        bool IsPrivateTorrent,
        TorrentAutonomyLevel Level,
        // Real-engine seams for the RESTART-RESUME leg. Null = test defaults.
        IReadOnlyList<(string ReaadmId, string Gid)>? EngineTargets = null,
        Func<string, string, bool>? RestorePosition = null);

    // Compose the plan (also exposed for the preview UI / count).
    public ProfileSwitchPlan Plan(SwitchContext ctx)
        => _cascade.Compose(ctx.From, ctx.To, ctx.IsLockedOrSet, ctx.InflightMagnets, ctx.PausedIds, ctx.ActiveTorrentCount);

    // Full switch. Delegates let tests inject engine seams; production wires the
    // real SharedAria2Engine through SettingsService.
    public ProfileSwitchResult Switch(
        SwitchContext ctx, SettingsStore store, ProfileStore profiles, SnapshotService snapshot, ApplyMarkerService marker,
        SwitchHysteresis hysteresis, ProfileRecoveryService recovery,
        GlobalApplier.ChangeGlobal change, GlobalApplier.GetGlobal get, ResumeOption resume,
        Func<string, string?, bool> restoreGlobal)
    {
        var now = ctx.Now;
        // 1. Hysteresis first.
        var hyst = hysteresis.Check(ctx.To.Id, now);
        if (!hyst.Allowed)
        {
            Journal("settings.profile_switch_refused", new { reason = hyst.Reason, remaining_s = hyst.RemainingSeconds, to = ctx.To.Id });
            return new ProfileSwitchResult(ctx.From.Id, ctx.To.Id, 0, 0, 0, 0, 0, false, "cooldown:" + hyst.Reason);
        }

        // 2. Gate decision for the whole switch.
        var decision = _gate.Evaluate(ctx.Level, ctx.IsPrivateTorrent, false, now,
            ctx.LastAutomaticActionUtc, ctx.AutomaticActionsToday, null);
        Journal("gate.decision", new { action = "profile_switch", allowed = decision.Allowed,
            reason = decision.Reason, from = ctx.From.Id, to = ctx.To.Id });
        if (!decision.Allowed)
        {
            Journal("settings.profile_switch_refused", new { reason = decision.Reason, to = ctx.To.Id });
            return new ProfileSwitchResult(ctx.From.Id, ctx.To.Id, 0, 0, 0, 0, 0, false, decision.Reason);
        }

        // 3. Compose + snapshot + marker (before any engine call).
        var plan = Plan(ctx);
        var touched = plan.LiveGlobal.Concat(plan.RestartResume).Concat(plan.RestartFresh).Concat(plan.AddOnly).Distinct().ToList();
        var opId = "switch-" + Guid.NewGuid().ToString("N");
        var touchedJson = System.Text.Json.JsonSerializer.Serialize(touched);
        recovery.Begin(opId, ctx.From.Id, ctx.To.Id, touchedJson, now); // phase: Started
        var snap = snapshot.Create(touched, now);
        recovery.MarkSnapshotted(opId, snap.SnapshotId, touchedJson, now); // phase: Snapshotted
        marker.Begin(opId, snap.SnapshotId, touched, now);

        // 4. Write active profile BEFORE engine calls (crash recovery matches).
        profiles.SetActive(ctx.To.Id, now);

        var applied = 0; var deferred = 0; var skipped = plan.SkippedOverride.Count + plan.SkippedInflight.Count; var failed = 0; var restored = 0;
        var failedLive = new List<string>();

        // 5. LIVE cascade through GlobalApplier semantics (read-back + normalization).
        var global = new GlobalApplier(store, _journal, _gate);
        foreach (var opt in plan.LiveGlobal)
        {
            // TASK 0.81 (C1): when the cap resolver is enabled, F9 does not apply
            // the three global cap options directly — it registers as a MEDIUM
            // contributor and the resolver applies the composed value.
            if (ResolverFeatureFlags.UseCapResolver && Caps.CapResolver.GlobalCapOptions.Contains(opt))
            {
                Journal("settings.profile_skipped_cap_resolver", new { option = opt, reason = "cap_resolver_enabled" });
                continue;
            }
            var r = global.Apply(opt, ctx.To.Values[opt], ctx.Level, ctx.IsPrivateTorrent, now, null, 0, change, get);
            if (r.Status is "applied" or "applied_normalized") applied++;
            else if (r.Status == "deferred") deferred++;
            else { failed++; failedLive.Add(opt); }
        }

        // 5b. Partial rollback: restore ONLY the failed keys to their snapshot
        // values; successful keys stay applied. Never a blanket rollback.
        if (failedLive.Count > 0)
        {
            var snapObj = store.GetSnapshot(snap.SnapshotId);
            foreach (var opt in failedLive)
                if (snapObj is not null && snapObj.Values.TryGetValue(opt, out var oldValue)
                    && restoreGlobal(opt, oldValue)) restored++;
            Journal("settings.profile_partial_rollback", new { keys = failedLive, restored });
        }

        // 6. RESTART-RESUME cascade through RestartResumeApplier (position restore).
        if (plan.RestartResume.Count > 0)
        {
            var rr = new RestartResumeApplier(_journal);
            var targets = ctx.EngineTargets is { Count: > 0 }
                ? ctx.EngineTargets.Select(t => new RestartResumeApplier.Target(t.ReaadmId, t.Gid, false)).ToList()
                : Enumerable.Range(0, ctx.ActiveTorrentCount)
                    .Select(i => new RestartResumeApplier.Target("reaadm-" + i, "g" + i, false)).ToList();
            foreach (var opt in plan.RestartResume)
            {
                var res = rr.Apply(targets, opt, ctx.To.Values[opt],
                    (g, o, v) => resume(g, o, v, out _, out _),
                    (g, o) => get(o),
                    (id, g) =>
                    {
                        if (ctx.RestorePosition is null || ctx.RestorePosition(id, g)) restored++;
                        return true;
                    }, now);
                applied += res.Applied; failed += res.Failed;
            }
        }

        // 7. RESTART-FRESH + ADD-ONLY are stored for next add, never applied on active.
        var router = new RestartFreshRouter(store, _journal);
        foreach (var opt in plan.RestartFresh)
        {
            var r = router.Route(opt, ctx.To.Values[opt], isActive: true, now);
            deferred++;
        }
        deferred += plan.AddOnly.Count;

        // 8. Mark engine calls applied, then complete marker + hysteresis.
        recovery.MarkApplied(opId, now); // phase: Applied
        marker.Complete(opId);
        recovery.Complete(opId, now);    // phase: Completed
        hysteresis.Record(ctx.To.Id, now);
        Journal("settings.profile_switched", new { from = ctx.From.Id, to = ctx.To.Id,
            applied, deferred, skipped, failed, position_restored = restored,
            gate = "allowed", live = plan.LiveGlobal.Count, resume = plan.RestartResume.Count,
            fresh = plan.RestartFresh.Count, skipped_locked = plan.SkippedOverride.Count });

        return new ProfileSwitchResult(ctx.From.Id, ctx.To.Id, applied, deferred, skipped, failed, restored, true, "allowed");
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
