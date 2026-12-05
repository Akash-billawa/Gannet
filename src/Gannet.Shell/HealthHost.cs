using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Engine;

namespace Gannet.Shell;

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
    private readonly TorrentJournal _journal;
    private bool _disposed;

    public event EventHandler<HealthSnapshot>? SnapshotPublished;

    public HealthHost(string profileRoot, TorrentJournal journal)
    {
        _journal = journal;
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
        var updated = _service.Config with
        {
            MasterEnabled = enabled,
            Version = Math.Max(_service.Config.Version, HealthStore.CurrentVersion)
        };
        if (!_store.TrySave(updated))
            return _service.Config.MasterEnabled;
        _service.Config = updated;
        _journal?.Append(JournalEvent.Create("health.flag_changed",
            evidence: new { enabled }));
        return _service.Config.MasterEnabled;
    }
    public bool IsSubscribed => _service.IsSubscribed;
    public event EventHandler<HealthScoreResult>? ResultPublished
    {
        add => _service.ResultPublished += value;
        remove => _service.ResultPublished -= value;
    }

    // Explicit, user-initiated on-demand read for the Health panel's Refresh
    // button. Never called by a poll loop; uses the already-running torrent
    // engine and returns null instead of starting one.
    public async Task<PieceAvailabilityResult?> ReadPieceAvailabilityAsync(string gid)
    {
        if (string.IsNullOrWhiteSpace(gid)) return null;
        var engine = SharedAria2Engine.TryGet(Aria2EngineRole.Torrent);
        if (engine is null) return null;

        JsonNode? status;
        try { status = await engine.TellStatusAsync(gid).ConfigureAwait(false); }
        catch
        {
            return Unavailable(gid, 0,
                "This torrent is not attached to the running engine; start or resume it, then refresh.");
        }

        var totalPieces = ReadInt(status?["numPieces"]);
        if (totalPieces <= 0)
        {
            var totalLength = ReadLong(status?["totalLength"]);
            var pieceLength = ReadLong(status?["pieceLength"]);
            if (totalLength > 0 && pieceLength > 0)
                totalPieces = (int)Math.Min(int.MaxValue,
                    (totalLength + pieceLength - 1) / pieceLength);
        }

        // aria2 exposes peer data only while a torrent is active. Calling
        // getPeers on a complete/paused GID returns an RPC error, which is a
        // normal state here, not a failed diagnostic.
        var state = status?["status"]?.ToString();
        if (!string.Equals(state, "active", StringComparison.OrdinalIgnoreCase))
        {
            var message = string.Equals(state, "complete", StringComparison.OrdinalIgnoreCase)
                ? "This torrent is complete; aria2 no longer reports peer piece maps. Availability is readable only while a torrent is active."
                : "This torrent is not active; aria2 does not report peer piece maps until it is running.";
            return Unavailable(gid, totalPieces, message);
        }

        JsonNode? peers;
        try { peers = await engine.GetPeersAsync(gid).ConfigureAwait(false); }
        catch
        {
            return Unavailable(gid, totalPieces,
                "aria2 did not provide peer piece maps for this active torrent; refresh to retry.");
        }
        if (peers is null)
            return Unavailable(gid, totalPieces,
                "aria2 returned no peer data for this active torrent; refresh to retry.");

        using var document = JsonDocument.Parse(peers.ToJsonString());
        return PieceAvailabilityInspector.Compute(
            gid, document.RootElement, totalPieces, DateTimeOffset.UtcNow);
    }

    private static PieceAvailabilityResult Unavailable(string gid, int totalPieces, string message)
        => new(gid, new Dictionary<int, int>(), 0, DateTimeOffset.UtcNow,
            HealthFacts.AvailabilityDisclosure)
        {
            TotalPieces = totalPieces,
            ReadError = message
        };

    private static int ReadInt(JsonNode? node)
        => int.TryParse(node?.ToString(), out var value) ? value : 0;

    private static long ReadLong(JsonNode? node)
        => long.TryParse(node?.ToString(), out var value) ? value : 0;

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
