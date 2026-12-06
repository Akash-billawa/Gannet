using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.PiecePriority;

// An event trigger from the shipped app. The service owns NO timer and issues
// NO RPC: applies happen only when a trigger arrives or an explicit user call
// is made (R-87-37, G11). DownloadAdded never auto-engages preview (R-87-17/23).
public sealed record PiecePriorityTrigger(
    string TorrentId,
    string Kind,
    long? FileSize,
    bool IsPrivate,
    DateTimeOffset AtUtc)
{
    public const string DownloadAdded = "download-added";
    public const string UserToggle = "user-toggle";
}

public interface IPiecePriorityEventSource
{
    event EventHandler<PiecePriorityTrigger>? Triggered;
}

// TASK 0.87 (F6, §4): the Core-side composition root for the Gate-routed
// per-torrent piece-priority actuator. It subscribes to triggers, translates
// modes to exact bt-prioritize-piece values, evaluates the shared Gate, journals
// change-only events and publishes results. It registers NO C1 contributor,
// calls NO GlobalApplier, reads NO bitfield on any cadence, and owns no loop.
public sealed class PiecePriorityService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly IPieceGateBudgetSource _budget;
    private IPiecePriorityEventSource? _source;
    private PiecePriorityState _state;
    private bool _disposed;

    public PiecePriorityService(
        PiecePriorityState state,
        IPieceGateBudgetSource? budget = null,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null,
        IPiecePriorityEventSource? source = null)
    {
        _state = state;
        _budget = budget ?? new InMemoryPieceGateBudgetSource();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
        _source = source;
        if (_source is not null) _source.Triggered += OnTriggered;
    }

    public PiecePriorityConfig Config => _state.Config;
    public PiecePriorityState State => _state;
    public PieceApplyResult? LastResult { get; private set; }
    public int ApplyRequestCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int BlockedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public bool IsSubscribed => _source is not null && !_disposed;

    public IReadOnlyDictionary<string, EngagementRecord> Engagements => _state.Engagements;

    // Mode state is readable from the store alone — no bitfield required (R-87-35).
    private readonly Dictionary<string, PieceMode> _latestModes = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, PieceMode> LatestModes =>
        new Dictionary<string, PieceMode>(_latestModes, StringComparer.OrdinalIgnoreCase);

    public event EventHandler<PieceApplyResult>? ApplyPublished;

    private void OnTriggered(object? sender, PiecePriorityTrigger trigger)
    {
        if (_disposed) return;
        // A DownloadAdded trigger applies the default mode (RarestFirst) with NO
        // engagement; a UserToggle trigger uses the recorded engagement/mode.
        if (trigger.Kind == PiecePriorityTrigger.DownloadAdded)
        {
            RequestApply(trigger.TorrentId, trigger.FileSize, PieceMode.RarestFirst,
                trigger.IsPrivate, TorrentAutonomyLevel.Automatic, trigger.AtUtc);
        }
        else if (trigger.Kind == PiecePriorityTrigger.UserToggle)
        {
            RequestApply(trigger.TorrentId, trigger.FileSize, null,
                trigger.IsPrivate, TorrentAutonomyLevel.Automatic, trigger.AtUtc);
        }
    }

    // ---------- Engagement (R-87-17..23) ----------

    public bool IsEngaged(string torrentId)
        => _state.Engagements.TryGetValue(torrentId, out var e) && e.Engaged;

    public EngagementSource EngagementSourceFor(string torrentId)
        => _state.Engagements.TryGetValue(torrentId, out var e) ? e.Source : EngagementSource.None;

    // The ONLY path that records engagement. Source must be a real user affordance,
    // never None (R-87-17/23). Callers are UI/user-action handlers only.
    public EngagementRecord Engage(string torrentId, EngagementSource source, DateTimeOffset? now = null)
    {
        if (source == EngagementSource.None)
            throw new ArgumentException("engagement source must be a user affordance", nameof(source));
        var record = new EngagementRecord(torrentId, true, source, now ?? _clock());
        PersistEngagement(record, "piece.preview_engaged");
        return record;
    }

    public EngagementRecord Disengage(string torrentId, EngagementSource source, DateTimeOffset? now = null)
    {
        if (source == EngagementSource.None)
            throw new ArgumentException("disengagement source must be a user affordance", nameof(source));
        var record = new EngagementRecord(torrentId, false, source, now ?? _clock());
        PersistEngagement(record, "piece.preview_disengaged");
        return record;
    }

    private void PersistEngagement(EngagementRecord record, string kind)
    {
        _state = _state.WithEngagement(record);
        _journal?.Append(JournalEvent.Create(kind, torrentId: record.TorrentId,
            actor: "user", autonomy: "AskFirst",
            evidence: new { source = record.Source.ToString(), engaged = record.Engaged, ts_utc = record.AtUtc.ToString("O") }));
        JournalEmissionCount++;
    }

    // R-87-33: preview-ready is computed ONLY by an injected on-demand reader.
    // This service never polls bitfield/getPeers and stores no probe.
    public PiecePreviewReadyResult PreviewReady(
        string torrentId,
        Func<string, PiecePreviewReadyResult> onDemandRead,
        DateTimeOffset? asOf = null)
    {
        ArgumentNullException.ThrowIfNull(onDemandRead);
        var result = onDemandRead(torrentId);
        return result with
        {
            AsOfUtc = asOf ?? _clock(),
            Basis = result.Basis + " " + PiecePreviewReadyResult.DisclosureText
        };
    }

    // ---------- Gate-routed apply (R-87-09..16, 24..30, 40) ----------

    public PieceApplyResult RequestApply(
        string torrentId,
        long? fileSize,
        PieceMode? requestedMode,
        bool isPrivate,
        TorrentAutonomyLevel autonomy,
        DateTimeOffset? now = null,
        bool sequentialApproximation = false)
    {
        var ts = now ?? _clock();
        var previous = _latestModes.TryGetValue(torrentId, out var pm) ? (PieceMode?)pm : null;

        // Master off / invalid config => inert, engine untouched (R-87-38).
        if (_disposed || !Config.MasterEnabled || !Config.IsValid)
        {
            var inert = new PieceApplyResult(torrentId, previous ?? Config.DefaultMode, null, null,
                PieceApplyResult.NoPrioritizeValue, false, false, ApplyStatus.Inert,
                "master-off-or-invalid", false, PieceFacts.HonestLimitsDisclosure, ts);
            LastResult = inert;
            return inert;
        }

        ApplyRequestCount++;

        // Engagement selects the preview mode unless the user explicitly overrode
        // it (R-87-22). No engagement => default mode (never auto-preview).
        var mode = requestedMode ?? (IsEngaged(torrentId) ? PieceMode.HeadTail : Config.DefaultMode);
        // AD-87-01 / R-87-11: strict sequential does not exist in aria2 1.37.0.
        // A Sequential request is a labelled head-heavy HeadTail approximation,
        // never a third mode and never a strict-ascending claim.
        var approximation = sequentialApproximation && mode == PieceMode.HeadTail;
        var effectiveConfig = approximation
            ? PiecePriorityEvaluator.SequentialApproximation(Config)
            : Config;
        var (head, tail, value, sizeDeferred) = PiecePriorityEvaluator.Translate(mode, effectiveConfig, fileSize);

        // Every apply routes through the shared Gate (R-87-24..27/29, G2/G13/G15).
        // RarestFirst is a no-write mode but is still evaluated and attributed.
        var effective = TorrentActionGatePolicy.EffectiveLevel(autonomy, isPrivate);
        var gate = new TorrentActionGatePolicy();
        var decision = gate.Evaluate(
            autonomy, isPrivate, false, ts,
            _budget.LastActionUtc(torrentId), _budget.ActionsToday(torrentId),
            _budget.RecentFlaps(torrentId));

        var restartRequired = value.Length > 0; // restart-scope per AD-87-01
        var applied = decision.Allowed;
        var status = applied ? ApplyStatus.Applied : ApplyStatus.GateBlocked;

        var result = new PieceApplyResult(
            torrentId, mode, head, tail, applied ? value : PieceApplyResult.NoPrioritizeValue,
            applied && restartRequired, applied, status, decision.Reason,
            sizeDeferred && applied,
            approximation
                ? PieceFacts.HonestLimitsDisclosure + " " + PieceFacts.SequentialDeferredDisclosure
                : PieceFacts.HonestLimitsDisclosure,
            ts, approximation);

        LastResult = result;
        _latestModes[torrentId] = mode;

        var kinds = new List<string>();
        if (previous is null || previous != mode) kinds.Add("piece.mode_changed");
        if (!applied) kinds.Add("piece.gate_blocked");
        else
        {
            _budget.RecordAction(torrentId, ts);
            if (restartRequired) kinds.Add("piece.restart_pending");
            if (sizeDeferred) kinds.Add("piece.size_deferred");
        }
        foreach (var kind in kinds.Distinct(StringComparer.Ordinal))
        {
            _journal?.Append(JournalEvent.Create(kind, torrentId: torrentId,
                actor: "system", autonomy: effective.ToString(),
                evidence: new
                {
                    mode_from = previous?.ToString() ?? "None", mode_to = mode.ToString(),
                    head_bytes = head, tail_bytes = tail,
                    gate_verdict = decision.Reason, restart_required = applied && restartRequired,
                    size_deferred = sizeDeferred, sequential_approximation = approximation,
                    reason = decision.Reason
                }));
            JournalEmissionCount++;
        }
        if (applied) AppliedCount++; else BlockedCount++;

        ApplyPublished?.Invoke(this, result);
        return result;
    }

    public void SetConfig(PiecePriorityConfig config)
    {
        if (_disposed) return;
        _state = _state.WithConfig(config);
        _journal?.Append(JournalEvent.Create("piece.config_changed",
            evidence: new { event_kind = "config_set", valid = config.IsValid }));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_source is not null) _source.Triggered -= OnTriggered;
        _source = null;
        _latestModes.Clear();
        LastResult = null;
        ApplyPublished = null;
    }
}
