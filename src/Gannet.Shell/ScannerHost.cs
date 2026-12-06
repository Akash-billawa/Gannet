using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Scanner;

namespace Gannet.Shell;

// TASK 0.90 (F24 / B12 / GOV-83-03 / G14): the SHIPPED app composition root for
// post-completion antivirus scanning and MOVE-only quarantine. NO C1 contributor, NO Gate bypass, NO direct file deletion from this class. All
// actions are Gate-adjudicated in the Core service; the shipped DownloadManager
// hooks run the real scanner process and the real file MOVE.
public sealed class ScannerHost : IDisposable
{
    private readonly ScannerStore _store;
    private readonly ScannerService _service;
    private bool _disposed;

    public ScannerHost(string profileRoot, TorrentJournal journal)
    {
        _store = new ScannerStore(Path.Combine(profileRoot, "scanner.json"), journal);
        _service = new ScannerService(_store.Load(), clock: () => DateTimeOffset.UtcNow, journal: journal);
        _service.ScanRequested += OnScanRequested;
        _service.ActionPublished += OnActionPublished;
        DownloadManager.ScannerCompletionHook += OnRowFinished;
        DownloadManager.ScannerTimeoutProvider = () => _service.Config.ScanTimeoutMs;
    }

    public ScannerService Service => _service;
    public ScannerConfig Config => _service.Config;

    private void OnRowFinished(DownloadRow row)
    {
        if (_disposed || row.State != DownloadState.Completed) return;
        _service.OnCompletion(row.FileNameText, row.TargetPath, DateTimeOffset.UtcNow);
    }

    // Run the real scan process in the shipped hook, then feed the real exit
    // code + output back into the service (never fabricate a result).
    private void OnScanRequested(object? sender, ScanRequest request)
    {
        if (_disposed) return;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            if (DownloadManager.ScannerHook is null) return;
            var observation = await DownloadManager.ScannerHook(request).ConfigureAwait(false);
            _service.RecordScanResult(observation, DateTimeOffset.UtcNow);
        });
    }

    // Perform the Gate-approved MOVE in the shipped hook (never delete).
    private void OnActionPublished(object? sender, FileActionResult result)
    {
        if (_disposed) return;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            if (DownloadManager.ScannerFileHook is null) return;
            await DownloadManager.ScannerFileHook(result).ConfigureAwait(false);
        });
    }

    // AD-90-03: explicit user opt-in records the per-torrent approval flag.
    public void RecordOptIn(string torrentId)
        => _service.RecordOptIn(torrentId, DateTimeOffset.UtcNow);

    public void RequestQuarantine(string torrentId, string sourcePath)
        => _service.RequestAction(FileAction.Quarantine, torrentId, sourcePath,
            TorrentAutonomyLevel.Automatic, DateTimeOffset.UtcNow);

    public void RequestRestore(string torrentId, string sourcePath)
        => _service.RequestAction(FileAction.Restore, torrentId, sourcePath,
            TorrentAutonomyLevel.Automatic, DateTimeOffset.UtcNow);

    public void ApplyConfigNow(ScannerConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DownloadManager.ScannerCompletionHook -= OnRowFinished;
        DownloadManager.ScannerTimeoutProvider = null;
        _service.ScanRequested -= OnScanRequested;
        _service.ActionPublished -= OnActionPublished;
        _service.Dispose();
    }
}
