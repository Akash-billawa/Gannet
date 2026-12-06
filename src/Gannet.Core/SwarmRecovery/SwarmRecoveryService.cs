using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;

namespace Gannet.Core.SwarmRecovery;

// An event trigger from the shipped app. The service owns NO timer and issues
// NO RPC; stall evaluation rides the existing narrow-key cadence.
public sealed record SwarmPollObservation(
    StallSnapshot Snapshot,
    RecoveryProgressState Progress,
    TorrentPrivacy Privacy,
    DateTimeOffset AtUtc);

public interface ISwarmSnapshotSource
{
    event EventHandler<SwarmPollObservation>? SnapshotPublished;
}

// TASK 0.88 (F2, §4): Core-side composition root for the Gate-routed recovery
// actuator. Registers NO C1 contributor, calls NO GlobalApplier, never writes
// a global PEX/LSD option, never fabricates a tracker-failure signal, and owns
// no polling loop. Every recovery is Gate-adjudicated and published for the
// shipped restart hook.
public sealed class SwarmRecoveryService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly IPieceGateBudgetSource _budget;
    private ISwarmSnapshotSource? _source;
    private SwarmRecoveryConfig _config;
    private bool _disposed;

    public SwarmRecoveryService(
        SwarmRecoveryConfig config,
        IPieceGateBudgetSource? budget = null,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null,
        ISwarmSnapshotSource? source = null)
    {
        _config = config;
        _budget = budget ?? new InMemoryPieceGateBudgetSource();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
        _source = source;
        if (_source is not null) _source.SnapshotPublished += OnSnapshot;
    }

    public SwarmRecoveryConfig Config => _config;
    public StallEvaluation? LastEvaluation { get; private set; }
    public SwarmRecoveryResult? LastResult { get; private set; }
    public int EvaluationCount { get; private set; }
    public int RecoveryRequestCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int BlockedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public bool IsSubscribed => _source is not null && !_disposed;

    private readonly Dictionary<string, StallEvaluation> _latest =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _advisedPexLsd =
        new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, StallEvaluation> LatestByTorrent =>
        new Dictionary<string, StallEvaluation>(_latest, StringComparer.OrdinalIgnoreCase);

    public event EventHandler<SwarmRecoveryResult>? RecoveryPublished;

    private void OnSnapshot(object? sender, SwarmPollObservation observation)
    {
        if (_disposed) return;
        OnObserverSnapshot(observation.Snapshot, observation.Progress,
            observation.Privacy, _config, observation.AtUtc);
    }

    // Pure evaluation + Gate-routed recovery, all from injected inputs.
    public StallEvaluation OnObserverSnapshot(
        StallSnapshot snapshot,
        RecoveryProgressState progress,
        TorrentPrivacy privacy,
        SwarmRecoveryConfig config,
        DateTimeOffset? now = null)
    {
        if (_disposed) return StallPlaceholder(snapshot);
        var ts = now ?? _clock();
        EvaluationCount++;
        var evaluation = SwarmRecoveryEvaluator.Evaluate(snapshot, config, progress, privacy, ts);
        var changed = !_latest.TryGetValue(snapshot.TorrentId, out var prior)
            || prior.IsStalled != evaluation.IsStalled || prior.Reason != evaluation.Reason;
        LastEvaluation = evaluation;
        _latest[snapshot.TorrentId] = evaluation;
        if (!evaluation.IsStalled)
            _advisedPexLsd.Remove(snapshot.TorrentId);

        if (changed && !string.IsNullOrEmpty(evaluation.Reason))
        {
            _journal?.Append(JournalEvent.Create("swarm.stall_detected", torrentId: snapshot.TorrentId,
                evidence: new { reason = evaluation.Reason, can_determine = evaluation.CanDetermine,
                    sub_signals = evaluation.SubSignals, privacy = privacy.ToString(),
                    stall = evaluation.IsStalled }));
            JournalEmissionCount++;
        }

        if (!SwarmRecoveryEvaluator.MayAutoRecover(evaluation, config))
            return evaluation; // Private/Unknown/inert => advisory only, never auto-recovered.

        // F2 owns its own recovery cooldown/budget in addition to the Gate.
        if (progress.LastRecoveryUtc is not null
            && (ts - progress.LastRecoveryUtc.Value).TotalMilliseconds < config.RecoveryCooldownMs)
            return evaluation;

        var action = SwarmRecoveryEvaluator.NextAction(progress, config);
        RequestRecovery(snapshot.TorrentId, action, privacy,
            TorrentAutonomyLevel.Automatic, config.Trackers, ts);
        return evaluation;
    }

    // Every recovery — including a manual call — is Gate-adjudicated (R-88-23).
    public SwarmRecoveryResult RequestRecovery(
        string torrentId,
        RecoveryAction action,
        TorrentPrivacy privacy,
        TorrentAutonomyLevel autonomy,
        IReadOnlyList<string> trackers,
        DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        if (_disposed || !_config.MasterEnabled || !_config.IsValid)
        {
            var inert = new SwarmRecoveryResult(torrentId, action, false, "master-off-or-invalid",
                Array.Empty<string>(), false, SwarmFacts.HonestLimitsDisclosure, ts);
            LastResult = inert;
            return inert;
        }

        RecoveryRequestCount++;
        var effectivePrivacy = privacy == TorrentPrivacy.Public ? false : true; // private-for-Gate
        var gate = new TorrentActionGatePolicy();
        var decision = gate.Evaluate(autonomy, effectivePrivacy, false, ts,
            _budget.LastActionUtc(torrentId), _budget.ActionsToday(torrentId),
            _budget.RecentFlaps(torrentId));

        // CircuitBreak is an advisory terminal state, not an engine write.
        var applied = decision.Allowed && action == RecoveryAction.SubstituteTrackers;
        var result = new SwarmRecoveryResult(
            torrentId, action, applied, decision.Reason,
            applied ? trackers.ToArray() : Array.Empty<string>(),
            applied, SwarmFacts.HonestLimitsDisclosure, ts);
        LastResult = result;

        var kind = !decision.Allowed ? "swarm.gate_blocked"
            : action == RecoveryAction.CircuitBreak ? "swarm.circuit_broken"
            : "swarm.recovery_requested";
        _journal?.Append(JournalEvent.Create(kind, torrentId: torrentId,
            actor: "system", autonomy: TorrentActionGatePolicy.EffectiveLevel(autonomy, effectivePrivacy).ToString(),
            evidence: new { action = action.ToString(), gate_verdict = decision.Reason,
                privacy = privacy.ToString(), restart_required = result.RestartRequired,
                attempt = _budget.ActionsToday(torrentId) + 1 }));
        JournalEmissionCount++;

        if (applied)
        {
            AppliedCount++;
            _budget.RecordAction(torrentId, ts);
            _journal?.Append(JournalEvent.Create("swarm.restart_pending", torrentId: torrentId,
                evidence: new { action = action.ToString(), gate_verdict = decision.Reason,
                    tracker_count = trackers.Count }));
            JournalEmissionCount++;
            RecoveryPublished?.Invoke(this, result);
        }
        else BlockedCount++;

        return result;
    }

    // AD-88-01: PEX/LSD are advisory only — journal, never write.
    public void AdvisePexLsd(string torrentId, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.EnablePexLsdAdvisory || string.IsNullOrWhiteSpace(torrentId)) return;
        if (!_advisedPexLsd.Add(torrentId)) return;
        _journal?.Append(JournalEvent.Create("swarm.flag_changed", torrentId: torrentId,
            evidence: new { advisory = "pex_lsd_global_add_only", disclosure = SwarmFacts.HonestLimitsDisclosure }));
        JournalEmissionCount++;
    }

    // §9 bounded stress: config edits are debounced. The pending value is
    // published at most once per settled distinct value, with a trailing settle.
    public const int ConfigDebounceMs = 250;

    private SwarmRecoveryConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(SwarmRecoveryConfig config, DateTimeOffset? now = null)
    {
        if (_disposed) return;
        _pendingConfig = config;
        _pendingAt = now ?? _clock();
    }

    // Immediate path for explicit user toggles (no debounce needed).
    public void ApplyConfigNow(SwarmRecoveryConfig config)
    {
        if (_disposed || config == _config) return;
        _pendingConfig = null;
        _config = config;
        _journal?.Append(JournalEvent.Create("swarm.config_changed",
            evidence: new { event_kind = "config_set", valid = config.IsValid }));
        JournalEmissionCount++;
    }

    public bool Settle(DateTimeOffset? now = null)
    {
        if (_disposed || _pendingConfig is null) return false;
        var ts = now ?? _clock();
        if ((ts - _pendingAt).TotalMilliseconds < ConfigDebounceMs) return false;
        var settled = _pendingConfig;
        _pendingConfig = null;
        if (settled == _config) return false; // change-only: no duplicate publish
        _config = settled;
        _journal?.Append(JournalEvent.Create("swarm.config_changed",
            evidence: new { event_kind = "config_set", valid = settled.IsValid }));
        JournalEmissionCount++;
        return true;
    }

    private static StallEvaluation StallPlaceholder(StallSnapshot s)
        => new(s.TorrentId, false, false, "disposed", Array.Empty<string>(), TorrentPrivacy.Unknown, s.AsOfUtc);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_source is not null) _source.SnapshotPublished -= OnSnapshot;
        _source = null;
        _latest.Clear();
        _advisedPexLsd.Clear();
        LastEvaluation = null;
        LastResult = null;
        RecoveryPublished = null;
    }
}
