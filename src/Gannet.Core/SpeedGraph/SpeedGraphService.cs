using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.SpeedGraph;

// TASK 0.96 (F26, §4): additive UI integration, NOT actuation. Samples are
// taken ONLY from the shipped DownloadRow.PropertyChanged("SpeedText") event
// (AD-96-02), kept in a bounded ring buffer, and rendered with built-in WPF
// shapes in the Shell. No timers/polling, no charting engine (AD-96-02).
public sealed class SpeedGraphService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private SpeedGraphConfig _config;
    private bool _disposed;
    private bool _noSampleJournaled;
    private readonly LinkedList<SpeedSample> _samples = new();
    private readonly Dictionary<string, SpeedSampleRecord> _records =
        new(StringComparer.OrdinalIgnoreCase);

    public SpeedGraphService(
        SpeedGraphConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public SpeedGraphConfig Config => _config;
    public int SampleCount => _samples.Count;
    public int PruneCount { get; private set; }
    public int DisplayRequestCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public SpeedDisplayRequest? LastDisplayRequest { get; private set; }
    public SpeedSampleRecord? LastSample { get; private set; }

    public event EventHandler<SpeedDisplayRequest>? DisplayToggleRequested;
    public event EventHandler<SpeedSampleRecord>? SamplePublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public SpeedSampleRecord? RecordFor(string eventId)
        => _records.TryGetValue(eventId, out var r) ? r : null;

    public IReadOnlyList<SpeedSample> Snapshot() => _samples.ToList();

    // Event-driven only: called from the shipped PropertyChanged("SpeedText")
    // handler; no fetch loop, no fabricated sample.
    public SpeedSampleRecord RecordSample(
        string eventId, string rowId, double bytesPerSecond, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var sample = new SpeedSample(rowId, bytesPerSecond, ts);
        _samples.AddLast(sample);
        _noSampleJournaled = false;
        Journal("speedgraph.sample_processed", eventId, new
        {
            row_id = rowId, bytes_per_second = bytesPerSecond,
            source = "PropertyChanged(SpeedText)", polling = false,
            new_charting_engine = false
        });
        var record = new SpeedSampleRecord(eventId, rowId, bytesPerSecond, _samples.Count, ts);
        _records[eventId] = record;
        LastSample = record;
        SamplePublished?.Invoke(this, record);
        return record;
    }

    // Bounded history: discard samples older than HistoryWindowSeconds.
    // Called on each event (not by a timer) — no polling loop.
    public int Prune(DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var cutoff = ts.AddSeconds(-_config.HistoryWindowSeconds);
        var removed = 0;
        while (_samples.Count > 0 && _samples.First!.Value.AtUtc < cutoff)
        {
            _samples.RemoveFirst();
            removed++;
        }
        if (removed > 0)
        {
            PruneCount += removed;
            Journal("speedgraph.history_pruned", "speedgraph:all", new
            {
                removed, retained = _samples.Count, window_seconds = _config.HistoryWindowSeconds
            });
        }
        return removed;
    }

    // User-initiated visibility only; no automatic display mutation.
    public SpeedDisplayRequest? RequestDisplay(
        string requestId, bool visible, string source, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        var ts = now ?? _clock();
        DisplayRequestCount++;
        var request = new SpeedDisplayRequest(requestId, visible, source, ts);
        LastDisplayRequest = request;
        Journal("speedgraph.display_toggled", requestId, new
        {
            visible, source, new_charting_engine = false, mainwindow_rewrite = false, no_rebind = true
        });
        DisplayToggleRequested?.Invoke(this, request);
        return request;
    }

    public SpeedSampleRecord RecordNoSample(string eventId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var record = new SpeedSampleRecord(eventId, "", 0, _samples.Count, ts);
        _records[eventId] = record;
        LastSample = record;
        if (!_noSampleJournaled)
        {
            _noSampleJournaled = true;
            Journal("speedgraph.flag_changed", eventId, new
            { flag = "default_behavior", reason = "no-sample" });
        }
        return record;
    }

    public void ApplyConfigNow(SpeedGraphConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("speedgraph.config_changed", "speedgraph:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private SpeedGraphConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(SpeedGraphConfig config, DateTimeOffset? now = null)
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
        Journal("speedgraph.config_changed", "speedgraph:all", new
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
        _samples.Clear();
        _records.Clear();
        LastDisplayRequest = null;
        LastSample = null;
        DisplayToggleRequested = null;
        SamplePublished = null;
    }
}
