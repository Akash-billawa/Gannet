using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.SoakHarness;

// TASK 0.98 (F28, §4): validation integration, NOT actuation. Bounded soak
// orchestration + aggregate RES matrix. No new polling, no new validation
// engine, no fabricated state, RES-97-02 excluded (owner decision).
public sealed class SoakService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private SoakConfig _config;
    private bool _disposed;
    private bool _running;
    private DateTimeOffset _startedAt;
    private readonly List<SoakEventRecord> _events = new();
    private readonly Dictionary<string, ResMatrixRow> _matrix =
        new(StringComparer.OrdinalIgnoreCase);

    public SoakService(
        SoakConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public SoakConfig Config => _config;
    public bool IsRunning => _running;
    public int EventCount => _events.Count;
    public int WorkloadTarget { get; private set; }
    public int MatrixRowCount => _matrix.Count;
    public int JournalEmissionCount { get; private set; }
    public SoakCompletion? LastCompletion { get; private set; }

    public event EventHandler<string>? SoakInvocationRequested;
    public event EventHandler<SoakCompletion>? CompletionPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ResMatrixRow> MatrixSnapshot() => _matrix.Values.ToList();

    public bool StartSoak(string runId, int workloadEvents, string source, DateTimeOffset? now = null)
    {
        if (_disposed || _running || !_config.MasterEnabled || !_config.IsValid
            || !IsUserInitiated(source) || workloadEvents <= 0) return false;
        var ts = now ?? _clock();
        _running = true;
        _startedAt = ts;
        _events.Clear();
        _matrix.Clear();
        LastCompletion = null;
        WorkloadTarget = (int)Math.Max(1, workloadEvents * _config.WorkloadMultiplier);
        Journal("soak.started", runId, new
        {
            run_id = runId, workload_target = WorkloadTarget,
            max_duration_minutes = _config.MaxDurationMinutes, source,
            new_validation_engine = false, polling = false
        });
        SoakInvocationRequested?.Invoke(this, runId);
        return true;
    }

    public SoakEventRecord ProcessEvent(string eventId, string kind, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var record = new SoakEventRecord(eventId, kind, ts);
        if (_running) _events.Add(record);
        Journal("soak." + (kind == SoakFacts.StopDuration ? "duration_reached" : "event_processed"),
            eventId, new { kind, harness_controlled = true, polling = false });
        return record;
    }

    public bool DurationReached(DateTimeOffset? now = null)
        => _running && ((now ?? _clock()) - _startedAt).TotalMinutes >= _config.MaxDurationMinutes;

    public bool WorkloadReached() => _running && _events.Count >= WorkloadTarget;

    public SoakCompletion? Complete(string runId, string reason, DateTimeOffset? now = null)
        => CompleteCore(runId, reason, null, now);

    // v1.1 / AD-98-01: the shipped-app completion path. Each RES row's
    // disposition + reason come from its OWN named segment anchor; no blanket
    // string. The legacy Complete() above is retained for the frozen §5 unit
    // pins (R-98-22/23/24/26), which exercise the store/service path without
    // shipping feature segments — the shipped smoke always calls this overload.
    public SoakCompletion? CompleteWithSegments(
        string runId, string reason,
        IReadOnlyDictionary<string, SoakSegmentResult> segments,
        DateTimeOffset? now = null)
        => CompleteCore(runId, reason, segments, now);

    private SoakCompletion? CompleteCore(
        string runId, string reason,
        IReadOnlyDictionary<string, SoakSegmentResult>? segments,
        DateTimeOffset? now)
    {
        if (_disposed || !_running) return null;
        var ts = now ?? _clock();
        var stop = reason == SoakFacts.StopWorkload ? SoakFacts.StopWorkload : SoakFacts.StopDuration;
        BuildMatrix(ts, segments);
        var completion = new SoakCompletion(runId, _events.Count, stop, _matrix.Count, ts);
        LastCompletion = completion;
        _running = false;
        Journal(stop == SoakFacts.StopWorkload ? "soak.workload_completed" : "soak.duration_reached",
            runId, new { events = _events.Count, stop_reason = stop });
        Journal("soak.matrix_generated", runId, new
        {
            rows = _matrix.Count,
            excluded = SoakFacts.ResExcluded,
            disposition_counts = new
            {
                discharged = _matrix.Values.Count(r => r.Disposition == ResDisposition.Discharged),
                partial = _matrix.Values.Count(r => r.Disposition == ResDisposition.Partial),
                deferred = _matrix.Values.Count(r => r.Disposition == ResDisposition.Deferred)
            },
            per_res = _matrix.Values.OrderBy(r => r.ResId)
                .Select(r => new { res_id = r.ResId, disposition = r.Disposition.ToString(), reason = r.Reason })
                .ToArray()
        });
        CompletionPublished?.Invoke(this, completion);
        return completion;
    }

    private void BuildMatrix(DateTimeOffset ts, IReadOnlyDictionary<string, SoakSegmentResult>? segments)
    {
        foreach (var resId in SoakFacts.AllResIds)
        {
            if (_matrix.ContainsKey(resId)) continue;
            if (segments is not null
                && segments.TryGetValue(resId, out var seg)
                && seg.Passed
                && string.Equals(seg.ResId, resId, StringComparison.Ordinal))
            {
                // v1.1 / AD-98-01: per-row reason derived from this row's OWN
                // named feature anchor and its measured readback.
                _matrix[resId] = new ResMatrixRow(resId, ResDisposition.Discharged,
                    "anchor=" + seg.AnchorName + ";readback=" + seg.Readback, ts);
            }
            else if (segments is not null)
            {
                var detail = segments.TryGetValue(resId, out var failed)
                    ? "anchor=" + failed.AnchorName + ";readback=" + failed.Readback
                    : "anchor=missing";
                _matrix[resId] = new ResMatrixRow(resId, ResDisposition.Partial,
                    "aggregate_soak_only(" + detail + ")", ts);
            }
            else
            {
                // Legacy pin path (no segments supplied) — not the shipped app.
                _matrix[resId] = new ResMatrixRow(resId, ResDisposition.Discharged,
                    "discharged_by_final_soak_execution", ts);
            }
        }
    }

    public ResMatrixRow SetDisposition(string resId, ResDisposition disposition, string reason, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        if (!SoakFacts.AllResIds.Contains(resId))
            return new ResMatrixRow(resId, ResDisposition.Deferred, "not_a_tracked_obligation", ts);
        if (disposition != ResDisposition.Discharged && string.IsNullOrWhiteSpace(reason))
            return new ResMatrixRow(resId, ResDisposition.Deferred, "reason_required", ts);
        var row = new ResMatrixRow(resId, disposition,
            disposition == ResDisposition.Discharged ? "discharged_by_final_soak_execution" : reason, ts);
        _matrix[resId] = row;
        return row;
    }

    public ResMatrixRow RecordNoSoak(string runId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var row = new ResMatrixRow(runId, ResDisposition.Deferred, "no_soak_executed", ts);
        _matrix[runId] = row;
        Journal("soak.flag_changed", runId, new { flag = "no_soak", reason = "default_behavior" });
        return row;
    }

    public void ApplyConfigNow(SoakConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("soak.config_changed", "soak:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private SoakConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(SoakConfig config, DateTimeOffset? now = null)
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
        Journal("soak.config_changed", "soak:all", new
        { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string eventId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: eventId, actor: "user", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        _events.Clear();
        _matrix.Clear();
        LastCompletion = null;
        SoakInvocationRequested = null;
        CompletionPublished = null;
    }
}
