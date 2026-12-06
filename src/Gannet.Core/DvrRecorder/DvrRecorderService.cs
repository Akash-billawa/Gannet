using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.DvrRecorder;

// TASK 0.93 (F15, §4): UI integration, NOT actuation. Rolling live capture of
// HLS playlists and dynamic-MPD DASH through the EXISTING segment paths. No
// C1, no Gate, no new muxer/probe/download path (AD-93-02/03).
public sealed class DvrRecorderService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private DvrRecorderConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, DvrCaptureResult> _captures =
        new(StringComparer.OrdinalIgnoreCase);

    public DvrRecorderService(
        DvrRecorderConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public DvrRecorderConfig Config => _config;
    public int StartCount { get; private set; }
    public int StopCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public DvrCaptureRequest? LastRequest { get; private set; }
    public DvrCaptureResult? LastResult { get; private set; }

    public event EventHandler<DvrCaptureRequest>? DvrCaptureRequested;
    public event EventHandler<DvrCaptureResult>? CapturePublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public DvrCaptureResult? ResultFor(string downloadId)
        => _captures.TryGetValue(downloadId, out var r) ? r : null;

    // Read-only classification before intent (no fetch loop, no pipeline).
    // liveSnapshot is the caller's one-shot probe result: "no ENDLIST" for HLS,
    // type="dynamic" for DASH. Static MPDs and ENDLIST playlists are not live.
    public string Classify(string? url, bool liveSnapshot)
    {
        if (!DvrLiveProbe.IsDashUrl(url) && !DvrLiveProbe.IsHlsUrl(url)) return DvrFacts.StatusRejected;
        return liveSnapshot ? DvrFacts.StatusCaptured : DvrFacts.StatusNotLive;
    }

    // Pre-capture user intent. Returns null when master off / config invalid /
    // non-user source / non-live source — no automatic capture, ever
    // (R-93-09/10, AD-93-02/03).
    public DvrCaptureRequest? StartCapture(
        string downloadId, string url, string variantId, string source,
        bool liveSnapshot, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        var classification = Classify(url, liveSnapshot);
        if (classification != DvrFacts.StatusCaptured) return null;
        var ts = now ?? _clock();
        StartCount++;
        var rolling = _config.RollingEnabled;
        var request = new DvrCaptureRequest(downloadId, url.Trim(), variantId ?? "", source, ts, rolling);
        LastRequest = request;
        _captures[downloadId] = new DvrCaptureResult(downloadId, request.Url, request.VariantId,
            "started", "", ts);
        Journal("dvr.recording_started", downloadId, new
        {
            url = request.Url, variant_id = request.VariantId, rolling,
            refresh_seconds = rolling ? _config.RollingRefreshSeconds : 0,
            one_shot_snapshot = !rolling, new_download_path = false, source
        });
        DvrCaptureRequested?.Invoke(this, request);
        return request;
    }

    // Change-only stop. reason = user_stop | snapshot_exhausted |
    // playlist_ended | manifest_static | max_duration. Only a real EXT-X-ENDLIST
    // or a live MPD that turned static is reported as a stream end; a user stop
    // and a duration cap never are.
    public DvrCaptureResult StopCapture(
        string downloadId, string reason, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var normalized = reason switch
        {
            DvrFacts.StopSnapshotExhausted => DvrFacts.StopSnapshotExhausted,
            DvrFacts.StopPlaylistEnded => DvrFacts.StopPlaylistEnded,
            DvrFacts.StopManifestStatic => DvrFacts.StopManifestStatic,
            DvrFacts.StopMaxDuration => DvrFacts.StopMaxDuration,
            _ => DvrFacts.StopUser
        };
        var prior = ResultFor(downloadId);
        if (prior is not null && prior.Status == DvrFacts.StatusCaptured && prior.StopReason == normalized)
            return prior;
        var sourceUrl = prior?.Url ?? "";
        var variant = prior?.VariantId ?? "";
        var result = new DvrCaptureResult(downloadId, sourceUrl, variant,
            DvrFacts.StatusCaptured, normalized, ts);
        _captures[downloadId] = result;
        LastResult = result;
        StopCount++;
        Journal(normalized == DvrFacts.StopSnapshotExhausted
                ? "dvr.snapshot_exhausted" : "dvr.recording_stopped",
            downloadId, new
            {
                stop_reason = normalized,
                // only a real playlist ENDLIST sets this; a user stop and a
                // duration cap are never reported as a stream end.
                endlist_signal = normalized == DvrFacts.StopPlaylistEnded,
                manifest_static_signal = normalized == DvrFacts.StopManifestStatic,
                stream_end_signal = normalized == DvrFacts.StopManifestStatic,
                rolling = prior?.Status == "started"
            });
        CapturePublished?.Invoke(this, result);
        return result;
    }

    // No-op capture: existing behavior applies (R-93-41 default unchanged).
    public DvrCaptureResult RecordNoCapture(string downloadId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var result = new DvrCaptureResult(downloadId, "", "", "default", "no_capture", ts);
        _captures[downloadId] = result;
        LastResult = result;
        Journal("dvr.flag_changed", downloadId, new
        { flag = "default_behavior", reason = "no-capture" });
        return result;
    }

    public void ApplyConfigNow(DvrRecorderConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("dvr.config_changed", "dvr:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private DvrRecorderConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(DvrRecorderConfig config, DateTimeOffset? now = null)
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
        Journal("dvr.config_changed", "dvr:all", new
        { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string downloadId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: downloadId, actor: "user", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _captures.Clear();
        LastRequest = null;
        LastResult = null;
        DvrCaptureRequested = null;
        CapturePublished = null;
    }
}
