using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.ToolbarResponsive;

// TASK 0.95 (F17, §4): UI integration, NOT actuation. Records WPF
// SizeChanged/DpiChanged events + user density intent and journals them; the
// shipped MainWindow path drives the real layout. No new layout engine,
// no MainWindow rewrite, no polling loop (AD-95-01).
public sealed class ToolbarResponsiveService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private ToolbarResponsiveConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, ToolbarAdaptationRecord> _records =
        new(StringComparer.OrdinalIgnoreCase);

    public ToolbarResponsiveService(
        ToolbarResponsiveConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public ToolbarResponsiveConfig Config => _config;
    public int SizeCount { get; private set; }
    public int DpiCount { get; private set; }
    public int DensityRequestCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public ToolbarDensityRequest? LastDensityRequest { get; private set; }
    public ToolbarAdaptationRecord? LastAdaptation { get; private set; }

    public event EventHandler<ToolbarDensityRequest>? DensityChangeRequested;
    public event EventHandler<ToolbarAdaptationRecord>? AdaptationPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public ToolbarAdaptationRecord? RecordFor(string eventId)
        => _records.TryGetValue(eventId, out var r) ? r : null;

    // Event-driven only. Size-based adaptation is already shipped; recording
    // here is observability + proof (no new layout logic).
    public ToolbarAdaptationRecord RecordSizeChanged(
        string eventId, double width, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        SizeCount++;
        return Publish(eventId, ToolbarFacts.TriggerSize, width, ts, "toolbar.size_adapted");
    }

    // AD-95-01: additive DpiChanged subscription driving the shipped path.
    public ToolbarAdaptationRecord RecordDpiChanged(
        string eventId, double width, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        DpiCount++;
        return Publish(eventId, ToolbarFacts.TriggerDpi, width, ts, "toolbar.dpi_adapted");
    }

    // User-initiated density only — no automatic inference (R-95-10/11).
    public ToolbarDensityRequest? RequestDensity(
        string requestId, ToolbarDensityPreference density, string source, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        var ts = now ?? _clock();
        DensityRequestCount++;
        var request = new ToolbarDensityRequest(requestId, density, source, ts);
        LastDensityRequest = request;
        Journal("toolbar.density_changed", requestId, new
        {
            density = density.ToString(), source, new_layout_engine = false,
            mainwindow_rewrite = false, no_rebind = true
        });
        DensityChangeRequested?.Invoke(this, request);
        return request;
    }

    public ToolbarAdaptationRecord RecordNoChange(string eventId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var record = new ToolbarAdaptationRecord(eventId, "none", 0, "default", ts);
        _records[eventId] = record;
        LastAdaptation = record;
        Journal("toolbar.flag_changed", eventId, new
        { flag = "default_behavior", reason = "no-change" });
        return record;
    }

    private ToolbarAdaptationRecord Publish(
        string eventId, string trigger, double width, DateTimeOffset ts, string journalKind)
    {
        var record = new ToolbarAdaptationRecord(eventId, trigger, width,
            ToolbarFacts.StatusAdapted, ts);
        _records[eventId] = record;
        LastAdaptation = record;
        Journal(journalKind, eventId, new
        {
            trigger, width, new_layout_engine = false, polling_loop = false,
            existing_path = "UpdateHeaderResponsiveLayout/ApplyToolbar"
        });
        AdaptationPublished?.Invoke(this, record);
        return record;
    }

    public void ApplyConfigNow(ToolbarResponsiveConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("toolbar.config_changed", "toolbar:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private ToolbarResponsiveConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(ToolbarResponsiveConfig config, DateTimeOffset? now = null)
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
        Journal("toolbar.config_changed", "toolbar:all", new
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
        _records.Clear();
        LastDensityRequest = null;
        LastAdaptation = null;
        DensityChangeRequested = null;
        AdaptationPublished = null;
    }
}
