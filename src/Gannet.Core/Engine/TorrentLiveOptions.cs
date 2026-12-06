namespace Gannet.Core.Engine;

// TASK 0.38 (AT-11 / D-044): the Live half of torrent apply-scope.
//
// TorrentOptionBuilder serializes every torrent knob into the per-job
// addTorrent option map. That map is honoured by aria2 only for per-GID
// options; the process-wide globals (max-overall-download-limit /
// max-overall-upload-limit / max-concurrent-downloads) are silently
// ignored in an addTorrent dictionary. They were therefore persisted in
// settings.json but never took effect anywhere (observed 2026-11-15: in a
// disposable profile aria2.getOption reported max-overall-download-limit
// empty for a job whose settings said 4096 B/s).
//
// This class provides the two complementary live surfaces:
//   * Global:  BuildGlobalOptionMap  - fed to aria2.changeGlobalOption;
//     applied process-wide (HTTP + BitTorrent) to the RUNNING engine.
//   * Per-GID: BuildPerGidOptionMap  - fed to aria2.changeOption for each
//     running torrent job; mirrors the per-job addTorrent map exactly for
//     the Live-scope knobs (per-torrent speed limits, peer cap, request
//     speed limit) so a settings save takes effect immediately instead of
//     on the next added torrent.
//
// Deliberately NOT live-applied (kept at add time / next torrent):
//   * seed-ratio / seed-time / bt-stop-timeout - pushing them onto running
//     jobs could stop a seeding row mid-flight without operator intent;
//   * DHT/PEX/LPD / enable-* / bt-tracker / bt-exclude-tracker - pushing
//     those onto running jobs risks leaking peer discovery or trackers in
//     ways the operator never chose for that row (private torrents!);
//   * enable-*/listen-port / dht-listen-port / interface - engine-spawn
//     semantics; see SharedAria2Engine spawn flags. Applied at next engine
//     start (next Gannet session) instead.
//   * max-open-files is NOT aria2's global option name (aria2 1.37 reports
//     bt-max-open-files only for BitTorrent jobs); the persistent
//     MaxOpenFiles knob keeps per-job semantics via the addTorrent map
//     (bt-max-open-files). It is intentionally absent here.
public static class TorrentLiveOptions
{
    public static Dictionary<string, string> BuildGlobalOptionMap(TorrentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // 0 means unlimited, matching aria2 semantics and the golden
        // option map. max-concurrent-downloads is omitted at 0 because
        // aria2 has no "inherit" there - it would either error or stop
        // the engine; the setting's own documentation is "0 = inherit".
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["max-overall-download-limit"] = settings.OverallDownloadLimitBytes.ToString(),
            ["max-overall-upload-limit"] = settings.OverallUploadLimitBytes.ToString(),
        };
        if (settings.ConcurrentTorrents > 0)
        {
            map["max-concurrent-downloads"] = settings.ConcurrentTorrents.ToString();
        }

        return map;
    }

    public static Dictionary<string, string> BuildPerGidOptionMap(TorrentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Order and values mirror TorrentOptionBuilder exactly so the
        // live surface can never drift from the add-time surface for the
        // Live knobs pinned by TorrentGoldenOptionMapTests.
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["max-download-limit"] = settings.PerTorrentDownloadLimitBytes.ToString(),
            ["max-upload-limit"] = settings.PerTorrentUploadLimitBytes.ToString(),
            ["bt-max-peers"] = settings.MaxPeersPerTorrent.ToString(),
            ["bt-request-peer-speed-limit"] = $"{settings.RequestPeerSpeedLimitKbps}K",
        };
    }
}
