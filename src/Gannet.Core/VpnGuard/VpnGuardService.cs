using System;
using System.Collections.Generic;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;

namespace Gannet.Core.VpnGuard;

// TASK 0.89 (F23, §4): Core-side Gate-routed actuator. NO C1 contributor, no
// GlobalApplier, no polling loop, no background bitfield/getPeers. Adapter
// observations are injected by the shipped host's NetworkChange event.
public sealed class VpnGuardService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly IPieceGateBudgetSource _budget;
    private VpnGuardConfig _config;
    private bool _disposed;

    public VpnGuardService(
        VpnGuardConfig config,
        IPieceGateBudgetSource? budget = null,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _budget = budget ?? new InMemoryPieceGateBudgetSource();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public VpnGuardConfig Config => _config;
    public VpnEvaluation? LastEvaluation { get; private set; }
    public VpnActionResult? LastResult { get; private set; }
    public int EvaluationCount { get; private set; }
    public int ActionRequestCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int BlockedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }

    public event EventHandler<VpnActionResult>? ActionPublished;

    // Pure evaluation + fail-safe action, all from injected inputs.
    public VpnEvaluation OnAdapterObservation(AdapterObservation observation, DateTimeOffset? now = null)
    {
        if (_disposed) return new VpnEvaluation(observation.AdapterId, AdapterState.Unknown,
            false, "disposed", false, now ?? _clock());
        var ts = now ?? _clock();
        EvaluationCount++;
        var evaluation = VpnGuardEvaluator.Evaluate(observation, ts);
        LastEvaluation = evaluation;
        Journal("vpn.adapter_state_changed", observation.AdapterId, new
        {
            adapter_state = evaluation.State.ToString(),
            can_determine = evaluation.CanDetermine,
            reason = evaluation.Reason
        });

        if (VpnGuardEvaluator.MayPause(evaluation, _config))
        {
            RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic, ts);
            Journal("vpn.adapter_lost", observation.AdapterId,
                new { adapter_state = evaluation.State.ToString(), reason = evaluation.Reason });
        }
        else if (VpnGuardEvaluator.MayResume(evaluation, _config))
        {
            RequestAction(VpnAction.ResumeAll, TorrentAutonomyLevel.Automatic, ts);
            Journal("vpn.adapter_restored", observation.AdapterId,
                new { adapter_state = evaluation.State.ToString(), reason = evaluation.Reason });
        }
        // Unknown => no auto action, never a false Bound claim (R-89-24/62).
        return evaluation;
    }

    // Every action is Gate-adjudicated (R-89-28/29/30/37).
    public VpnActionResult RequestAction(
        VpnAction action,
        TorrentAutonomyLevel autonomy,
        DateTimeOffset? now = null,
        int oldProcessId = -1,
        int newProcessId = -1)
    {
        var ts = now ?? _clock();
        if (_disposed || !_config.MasterEnabled || !_config.IsValid)
        {
            var inert = new VpnActionResult(action, false, "master-off-or-invalid", false,
                oldProcessId, newProcessId, VpnFacts.HonestLimitsDisclosure, ts);
            LastResult = inert;
            return inert;
        }

        ActionRequestCount++;
        var gate = new TorrentActionGatePolicy();
        var decision = gate.Evaluate(autonomy, false, false, ts,
            _budget.LastActionUtc("vpn:all"), _budget.ActionsToday("vpn:all"),
            _budget.RecentFlaps("vpn:all"));

        var applied = decision.Allowed;
        var restartRequired = action == VpnAction.EngineRestart;
        var result = new VpnActionResult(action, applied, decision.Reason,
            applied && restartRequired, oldProcessId, newProcessId,
            VpnFacts.HonestLimitsDisclosure, ts);
        LastResult = result;

        Journal(applied ? "vpn.restart_pending" : "vpn.gate_blocked", "vpn:all", new
        {
            action = action.ToString(), gate_verdict = decision.Reason,
            restart_required = result.RestartRequired,
            old_pid = oldProcessId, new_pid = newProcessId
        });

        if (applied)
        {
            AppliedCount++;
            _budget.RecordAction("vpn:all", ts);
            Journal(action == VpnAction.PauseAll ? "vpn.torrents_paused"
                : action == VpnAction.ResumeAll ? "vpn.torrents_resumed" : "vpn.restart_pending",
                "vpn:all", new { action = action.ToString(), gate_verdict = decision.Reason });
            ActionPublished?.Invoke(this, result);
        }
        else BlockedCount++;

        return result;
    }

    // §9 bounded stress: config edits are debounced (at most one publish per
    // settled distinct value, with a trailing settle).
    public const int ConfigDebounceMs = 250;
    private VpnGuardConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(VpnGuardConfig config, DateTimeOffset? now = null)
    {
        if (_disposed) return;
        _pendingConfig = config;
        _pendingAt = now ?? _clock();
    }

    public bool Settle(DateTimeOffset? now = null)
    {
        if (_disposed || _pendingConfig is null) return false;
        var ts = now ?? _clock();
        if ((ts - _pendingAt).TotalMilliseconds < ConfigDebounceMs) return false;
        var settled = _pendingConfig;
        _pendingConfig = null;
        if (settled == _config) return false;
        _config = settled;
        Journal("vpn.config_changed", "vpn:all", new { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    // Immediate path for explicit user toggles.
    public void ApplyConfigNow(VpnGuardConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("vpn.config_changed", "vpn:all", new { event_kind = "config_set", valid = config.IsValid });
    }

    private void Journal(string kind, string torrentId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: torrentId, actor: "system",
            evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LastEvaluation = null;
        LastResult = null;
        ActionPublished = null;
    }
}
