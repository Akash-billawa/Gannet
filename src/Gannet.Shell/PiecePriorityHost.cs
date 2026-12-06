using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;

namespace Gannet.Shell;

// TASK 0.87 (F6 / B10 / GOV-83-03 / G14): the SHIPPED app composition root for
// the Gate-routed per-torrent piece-priority actuator. Instantiated in
// SettingsService's ctor. NO C1 contributor, NO Gate bypass, NO engine write
// from this class: it publishes an PieceApplyResult and the shipped hook in
// DownloadManager performs the Gate-attributed persist + reconnect. It owns no
// timer/polling loop and never reads bitfield/getPeers on a cadence.
public sealed class PiecePriorityHost : IDisposable
{
    private readonly PiecePriorityStore _store;
    private readonly PiecePriorityService _service;
    private bool _disposed;

    public event EventHandler<PieceApplyResult>? ApplyPublished
    {
        add => _service.ApplyPublished += value;
        remove => _service.ApplyPublished -= value;
    }

    public PiecePriorityHost(string profileRoot, TorrentJournal journal)
    {
        _store = new PiecePriorityStore(Path.Combine(profileRoot, "piece-priority.json"), journal);
        _service = new PiecePriorityService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
    }

    public PiecePriorityService Service => _service;
    public PiecePriorityConfig Config => _service.Config;
    public bool IsSubscribed => _service.IsSubscribed;

    // Supplied by the shipped app: file size + private flag for a live gid.
    // No background RPC — this is a row lookup, not a poll.
    public Func<string, (long? FileSize, bool IsPrivate)>? TorrentInfoProvider { get; set; }

    // A complete user gesture: record the engagement, then publish a
    // Gate-routed apply (the only path that reaches the engine).
    public PieceApplyResult EngageAndApply(
        string gid, EngagementSource source, PieceMode? mode = null,
        bool sequentialApproximation = false)
    {
        Engage(gid, source);
        var (size, isPrivate) = TorrentInfoProvider?.Invoke(gid) ?? (null, false);
        var target = mode ?? (_service.IsEngaged(gid) ? PieceMode.HeadTail : PieceMode.RarestFirst);
        return _service.RequestApply(gid, size, target, isPrivate,
            TorrentAutonomyLevel.Automatic, now: null,
            sequentialApproximation: sequentialApproximation);
    }

    public PieceApplyResult DisengageAndApply(string gid, EngagementSource source)
    {
        Disengage(gid, source);
        var (size, isPrivate) = TorrentInfoProvider?.Invoke(gid) ?? (null, false);
        return _service.RequestApply(gid, size, PieceMode.RarestFirst, isPrivate,
            TorrentAutonomyLevel.Automatic);
    }

    public bool SetMasterEnabled(bool enabled)
    {
        _service.SetConfig(_service.Config with { MasterEnabled = enabled });
        _store.TrySave(_service.State);
        return _service.Config.MasterEnabled;
    }

    public void SetHeadTailPercent(double head, double tail)
    {
        _service.SetConfig(_service.Config with { HeadPercent = head, TailPercent = tail });
        _store.TrySave(_service.State);
    }

    public EngagementRecord Engage(string torrentId, EngagementSource source)
    {
        var rec = _service.Engage(torrentId, source);
        _store.TrySave(_service.State);
        return rec;
    }

    public EngagementRecord Disengage(string torrentId, EngagementSource source)
    {
        var rec = _service.Disengage(torrentId, source);
        _store.TrySave(_service.State);
        return rec;
    }

    // Event-driven entry points (no polling loop). A PiecePriorityTrigger is
    // delivered by the shipped app on download-added / user-toggle; DownloadAdded
    // applies RarestFirst with NO engagement, and a user toggle uses the recorded
    // engagement/mode. Both route through the Gate in the service.
    public PieceApplyResult OnDownloadAdded(string gid, long? fileSize, bool isPrivate)
        => _service.RequestApply(gid, fileSize, PieceMode.RarestFirst, isPrivate,
            TorrentAutonomyLevel.Automatic);

    public PieceApplyResult ApplyMode(
        string gid, long? fileSize, PieceMode mode, bool isPrivate,
        bool sequentialApproximation = false)
        => _service.RequestApply(gid, fileSize, mode, isPrivate,
            TorrentAutonomyLevel.Automatic, now: null,
            sequentialApproximation: sequentialApproximation);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.Dispose();
    }
}
