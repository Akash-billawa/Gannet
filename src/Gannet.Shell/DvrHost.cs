using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.DvrRecorder;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Shell;

// TASK 0.93 (F15 / PANEL-DVR / GOV-83-03): the SHIPPED app composition root
// for rolling live recording (HLS and dynamic-MPD DASH). UI integration ONLY —
// no C1 contributor, no Gate call, no new muxer/probe, no new download path.
// Recording re-reads the live manifest once per refresh interval and appends
// each NEW segment through the existing segment downloaders.
//
// DASH uses the shipped parser's allowDynamic mode and the shipped DashMuxer
// once at Stop & Save; there is no parallel parser or a bypass. A non-live
// source (HLS with EXT-X-ENDLIST, static MPD) is refused by the read-only
// DvrLiveProbe; the single-file capture path stays available for non-rolling
// configs.
public sealed class DvrHost : IDisposable
{
    private readonly DvrStore _store;
    private readonly DvrRecorderService _service;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private CancellationTokenSource? _rollingCts;
    private Task<LiveRecordingResult>? _rollingTask;
    private string _rollingId = "";
    private string? _rollingTarget;
    private long _recordedBytes;
    private bool _disposed;

    // Static UI-side request edge. The panel publishes a USER-INITIATED capture
    // request here; MainWindow consumes it and builds the existing HLS stream
    // state (StreamType "hls", .ts/.mp4 target extension, Category/Description
    // "DVR") before calling the shipped AddDownloadAsync, or starts a rolling
    // recording session through StartRollingSession.
    public static Action<DvrCaptureRequest>? DvrCaptureRequested;

    public DvrHost(string profileRoot, TorrentJournal journal)
    {
        _store = new DvrStore(Path.Combine(profileRoot, "dvr-recorder.json"), journal);
        _service = new DvrRecorderService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow,
            journal: journal);
    }

    public DvrRecorderService Service => _service;
    public DvrRecorderConfig Config => _service.Config;
    public DvrStore Store => _store;

    public bool IsRecording => _rollingTask is { IsCompleted: false };
    public bool IsDashRecording { get; private set; }
    public long RecordedBytes => Interlocked.Read(ref _recordedBytes);
    public string? RecordingTarget => _rollingTarget;
    public LiveRecordingResult? LastRollingResult { get; private set; }

    public event EventHandler<LiveRecordingResult>? RollingCompleted;
    public event EventHandler<long>? RollingProgress;

    // Bounded, read-only, single fetch. The shipped HLS path already parses the
    // playlist; this helper reads ONLY the metadata text needed to decide
    // "live snapshot at this instant". No loop, no muxer, no pipeline mutation.
    private static bool ProbeLiveOnce(string url)
    {
        if (!DvrLiveProbe.IsHlsUrl(url) && !DvrLiveProbe.IsDashUrl(url)) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            // GetAwaiter().GetResult() is safe here: HttpClient continuations run
            // on the thread pool, so a UI caller is not deadlocked.
            var text = http.GetStringAsync(url).GetAwaiter().GetResult();
            return DvrLiveProbe.IsDashUrl(url)
                ? DvrLiveProbe.IsLiveDash(text)
                : DvrLiveProbe.IsLiveSnapshot(text);
        }
        catch
        {
            // Fail closed: an unreachable/unreadable manifest is NOT a live
            // snapshot. No capture is started for an unknown stream.
            return false;
        }
    }

    // Pre-capture user invocation. When the caller already knows the live
    // classification (e.g. the smoke fixture read it once), pass it explicitly
    // and NO network fetch happens. If it is not known, the HLS playlist text
    // is fetched exactly once (read-only). A DASH URL is refused by the shipped
    // Classify path with no fetch at all.
    public DvrCaptureRequest? StartCapture(
        string url, string variantId, string source, bool? liveSnapshot = null)
    {
        var target = url?.Trim() ?? "";
        var live = liveSnapshot ?? ProbeLiveOnce(target);
        return _service.StartCapture(
            Guid.NewGuid().ToString("N"), target, variantId ?? "", source, live,
            DateTimeOffset.UtcNow);
    }

    // Start the rolling recorder for a live HLS request. The caller supplies the
    // final target path (the panel/MainWindow owns the download directory); the
    // session appends new segments until cancellation, ENDLIST, or the
    // configured maximum duration.
    public bool StartRollingSession(DvrCaptureRequest request, string targetPath)
    {
        if (_disposed || request is null || string.IsNullOrWhiteSpace(targetPath)) return false;
        if (!_service.Config.RollingEnabled) return false;
        if (IsRecording) return false;
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri)) return false;

        _rollingId = request.DownloadId;
        _rollingTarget = targetPath;
        Interlocked.Exchange(ref _recordedBytes, 0);
        _rollingCts = new CancellationTokenSource();
        var token = _rollingCts.Token;
        var refresh = TimeSpan.FromSeconds(_service.Config.RollingRefreshSeconds);
        var maxDuration = TimeSpan.FromMinutes(_service.Config.MaxRecordingMinutes);
        var isDash = DvrLiveProbe.IsDashUrl(request.Url);
        IsDashRecording = isDash;
        Action<long, long> onBytes = (bytes, _) =>
        {
            Interlocked.Exchange(ref _recordedBytes, bytes);
            try { RollingProgress?.Invoke(this, bytes); } catch { }
        };

        _rollingTask = isDash
            ? Task.Run(() => new DashLiveRecorder(_http).RecordLiveAsync(
                uri, targetPath, request.VariantId, audioId: null,
                refresh, maxDuration, onBytes, token))
            : Task.Run(() => new HlsDownloader(_http, connections: 4).RecordLiveAsync(
                uri, targetPath, refresh, maxDuration, onBytes, token));

        _ = _rollingTask.ContinueWith(task =>
        {
            LiveRecordingResult result;
            if (task.Status == TaskStatus.RanToCompletion && task.Result is { } ok)
                result = ok;
            else
                result = new LiveRecordingResult(RecordedBytes, 0, DvrFacts.StopUser,
                    TimeSpan.Zero, targetPath, isDash ? "dash" : "hls");
            LastRollingResult = result;
            // Only a real ENDLIST or the duration cap uses that stop reason; a
            // cancellation is the user's Stop & Save.
            var reason = result.StopReason switch
            {
                "playlist_ended" => DvrFacts.StopPlaylistEnded,
                "manifest_static" => DvrFacts.StopManifestStatic,
                "max_duration" => DvrFacts.StopMaxDuration,
                _ => DvrFacts.StopUser
            };
            try { _service.StopCapture(_rollingId, reason, DateTimeOffset.UtcNow); } catch { }
            try { RollingCompleted?.Invoke(this, result); } catch { }
        }, TaskScheduler.Default);
        return true;
    }

    // Stop & Save: cancel the refresh loop, wait (bounded) for the last segment
    // to land, then report the recorded file. Never deletes the partial file.
    public async Task<DvrCaptureResult> StopRollingAsync(string id)
    {
        var task = _rollingTask;
        if (task is not null && !task.IsCompleted)
        {
            try { _rollingCts?.Cancel(); } catch { }
            try { await task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false); } catch { }
        }
        _rollingTask = null;
        _rollingCts?.Dispose();
        _rollingCts = null;

        var existing = _service.ResultFor(id);
        if (existing is null || existing.Status == "started")
            return _service.StopCapture(id, DvrFacts.StopUser, DateTimeOffset.UtcNow);
        return existing;
    }

    // Change-only stop for the one-shot (non-rolling) path.
    public DvrCaptureResult StopCapture(string id, string reason)
        => _service.StopCapture(id, reason, DateTimeOffset.UtcNow);

    public void ApplyConfigNow(DvrRecorderConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _rollingCts?.Cancel(); } catch { }
        try { _rollingCts?.Dispose(); } catch { }
        _rollingCts = null;
        _rollingTask = null;
        try { _http.Dispose(); } catch { }
        DvrCaptureRequested = null;
        RollingCompleted = null;
        RollingProgress = null;
        _service.Dispose();
    }
}
