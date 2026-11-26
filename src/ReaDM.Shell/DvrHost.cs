using System;
using System.IO;
using System.Net.Http;
using ReaDM.Core.DvrRecorder;
using ReaDM.Core.Journal;

namespace ReaDM.Shell;

// TASK 0.93 (F15 / PANEL-DVR / GOV-83-03): the SHIPPED app composition root
// for the ONE-SHOT HLS playlist snapshot recorder. UI integration ONLY — no C1
// contributor, no Gate call, no new muxer/probe, no new download path, no
// playlist refresh/re-fetch loop, no polling engine loop (AD-93-02/03).
//
// v1 captures only the finite segment list present when the user starts. Live
// DASH is a documented CANNOT (DashManifest.cs:61-64 rejects type="dynamic");
// this host never adds a parser path or a bypass. Non-live HLS (a playlist
// containing #EXT-X-ENDLIST) is refused through the read-only DvrLiveProbe.
// Mirrors the shipped 0.92 AudioExtractHost / VariantPickerHost patterns.
public sealed class DvrHost : IDisposable
{
    private readonly DvrStore _store;
    private readonly DvrRecorderService _service;
    private bool _disposed;

    // Static UI-side request edge. The panel publishes a USER-INITIATED
    // one-shot capture request here; MainWindow consumes it and builds the
    // existing HLS stream state (StreamType "hls", .ts/.mp4 target extension,
    // Category/Description "DVR") before calling the shipped AddDownloadAsync.
    // Declared as a delegate field (not a C# event) so UI code can publish,
    // mirroring the shipped AudioExtractHost.AudioExtractRequested edge exactly.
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

    // Bounded, read-only, single fetch. The shipped HLS path already parses the
    // playlist; this helper reads ONLY the metadata text needed to decide
    // "live snapshot at this instant". No loop, no muxer, no pipeline mutation.
    private static bool ProbeLiveOnce(string url)
    {
        if (!DvrLiveProbe.IsHlsUrl(url)) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            // GetAwaiter().GetResult() is safe here: HttpClient continuations run
            // on the thread pool, so a UI caller is not deadlocked.
            var text = http.GetStringAsync(url).GetAwaiter().GetResult();
            return DvrLiveProbe.IsLiveSnapshot(text);
        }
        catch
        {
            // Fail closed: an unreachable/unreadable playlist is NOT a live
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
        bool live;
        if (liveSnapshot.HasValue)
        {
            live = liveSnapshot.Value;
        }
        else if (DvrLiveProbe.IsDashUrl(target))
        {
            // Documented CANNOT — refuse via Classify (dash_live_cannot), no fetch.
            live = false;
        }
        else
        {
            live = ProbeLiveOnce(target);
        }
        return _service.StartCapture(
            Guid.NewGuid().ToString("N"), target, variantId ?? "", source, live,
            DateTimeOffset.UtcNow);
    }

    // Change-only stop. reason = DvrFacts.StopUser | DvrFacts.StopSnapshotExhausted.
    // Snapshot exhaustion is a finite-list exhaustion event, NEVER a fabricated
    // ENDLIST/stream-end signal.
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
        DvrCaptureRequested = null;
        _service.Dispose();
    }
}
