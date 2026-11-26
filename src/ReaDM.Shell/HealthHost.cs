using System;
using System.Collections.Generic;
using ReaDM.Core.Health;
using ReaDM.Core.Journal;
using ReaDM.Core.Rules;
using ReaDM.Core.Engine;

namespace ReaDM.Shell;

// TASK 0.86 (F12 / B9 / GOV-83-03 / G14): the SHIPPED app composition root for
// read-only Health Score diagnostics. Instantiated in SettingsService's ctor,
// driven from DownloadManager.HealthPollHook (the SAME existing TellStatusAsync
// poll, off the UI thread, no new RPC), and publishes HealthScoreResults to the
// UI layer. NO C1 contributor, Gate call, engine write, torrent action, or
// per-torrent option write. bitfield/getPeers are never read on the cadence.
public sealed class HealthHost : IHealthSnapshotSource, IDisposable
{
    private readonly HealthStore _store;
    private readonly HealthService _service;
    private bool _disposed;

    public event EventHandler<HealthSnapshot>? SnapshotPublished;

    public HealthHost(string profileRoot, TorrentJournal journal)
    {
        _store = new HealthStore(System.IO.Path.Combine(profileRoot, "health.json"), journal);
        _service = new HealthService(this, _store.Load(), () => DateTimeOffset.UtcNow, journal);
    }

    public HealthService Service => _service;
    public HealthConfig Config => _service.Config;

    // DP-07: master enable/disable for health display (read-only; no engine effect).
    public bool SetMasterEnabled(bool enabled)
    {
        // HealthService suppresses publication and clears LatestByTorrent on the
        // next snapshot when MasterEnabled=false (R-86-35); no direct state poke.
        _service.Config = _service.Config with { MasterEnabled = enabled };
        return _service.Config.MasterEnabled;
    }
    public bool IsSubscribed => _service.IsSubscribed;
    public event EventHandler<HealthScoreResult>? ResultPublished
    {
        add => _service.ResultPublished += value;
        remove => _service.ResultPublished -= value;
    }

    // Called from the real background TellStatus poll hook with Observer narrow keys.
    public void OnEnginePoll(IReadOnlyList<DownloadManager.HealthPollObservation> observations, DateTimeOffset now)
    {
        if (_disposed) return;
        foreach (var obs in observations)
        {
            long? Num(string k) => obs.Status.TryGetValue(k, out var s) && long.TryParse(s, out var v) ? v : null;
            bool? Bool(string k) => obs.Status.TryGetValue(k, out var s) && bool.TryParse(s, out var v) ? v : null;

            var snapshot = HealthSnapshotBuilder.Build(
                torrentId: obs.Gid,
                builtAtUtc: now,
                maxFactAge: HealthSnapshotBuilder.DefaultMaxFactAge,
                numSeeders: Num("numSeeders"),
                connections: Num("connections"),
                downloadSpeed: Num("downloadSpeed"),
                uploadSpeed: Num("uploadSpeed"),
                completedLength: Num("completedLength"),
                totalLength: Num("totalLength"),
                status: obs.Status.TryGetValue("status", out var st) ? st : null,
                seeder: Bool("seeder"),
                engineRunning: obs.EngineRunning ? TriBool.True : TriBool.False);
            SnapshotPublished?.Invoke(this, snapshot);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SnapshotPublished = null;
        _service.Dispose();
    }
}
