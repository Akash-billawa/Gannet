using System;
using System.IO;
using Gannet.Core.AudioExtract;
using Gannet.Core.Journal;

namespace Gannet.Shell;

// TASK 0.92 (F14 / PANEL-AUDIO-EXTRACT / GOV-83-03): the SHIPPED app
// composition root for the direct-audio-track quick action. UI integration
// ONLY — no C1 contributor, no Gate call, no new muxer/probe, no new download
// path, no AutoConvert engine flag, no polling loop. Conversion is ALREADY
// shipped (DashMuxer.ExtractAudio + bundled ffmpeg); this host only records
// user intent + format attribution and publishes the request on the static
// UI edge that MainWindow consumes to drive the shipped AddDownloadAsync
// audio-only path (AD-92-02/03). Mirrors VariantPickerHost / ScannerHost.
public sealed class AudioExtractHost : IDisposable
{
    private readonly AudioStore _store;
    private readonly AudioExtractService _service;
    private bool _disposed;

    // Static UI-side request edge. The panel publishes a user-invoked request
    // here; MainWindow consumes it and builds the existing audio-only state
    // (StreamType="music", DashVideoId="audio", Category "Music", .m4a/.mp3
    // target extension) before calling the shipped AddDownloadAsync. Declared
    // as a delegate field (not a C# event) so UI code can publish, mirroring
    // the shipped VariantPickerHost.VariantSelectionRequested edge exactly.
    public static Action<AudioExtractRequest>? AudioExtractRequested;

    public AudioExtractHost(string profileRoot, TorrentJournal journal)
    {
        _store = new AudioStore(Path.Combine(profileRoot, "audio-extract.json"), journal);
        _service = new AudioExtractService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow,
            journal: journal);
    }

    public AudioExtractService Service => _service;
    public AudioExtractConfig Config => _service.Config;
    public AudioStore Store => _store;

    // Pre-download user invocation. The download id is generated here because
    // the quick-action affordance has no row yet; the returned request carries
    // the id so the caller can attribute the matching format selection.
    public AudioExtractRequest? Invoke(string url, AudioFormat format, string source)
        => _service.Invoke(Guid.NewGuid().ToString("N"), url, format, source, DateTimeOffset.UtcNow);

    public AudioExtractSelection RecordSelection(string downloadId, string url, AudioFormat format, string source)
        => _service.RecordSelection(downloadId, url, format, source, DateTimeOffset.UtcNow);

    public AudioExtractSelection RecordDefault(string downloadId, string url)
        => _service.RecordDefault(downloadId, url, DateTimeOffset.UtcNow);

    // Shipped DRM refusal is never a bypass — record only what the shipped
    // path already decided (R-92-26/28).
    public AudioExtractSelection RecordDrmRefused(string downloadId, string url)
        => _service.RecordDrmRefused(downloadId, url, DateTimeOffset.UtcNow);

    public void ApplyConfigNow(AudioExtractConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AudioExtractRequested = null;
        _service.Dispose();
    }
}
