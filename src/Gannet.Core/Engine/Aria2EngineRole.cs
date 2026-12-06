namespace Gannet.Core.Engine;

// TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process",
// Page 20/24; also: 0Q-03): the explicitly-assigned lane of a managed aria2c
// child process.
//   0 = Torrent       - exclusively for BitTorrent payload jobs: full
//                       BitTorrent startup options (dht, listen-ports, lpd,
//                       disk-cache, interface, session file).
//   1 = Http          - for non-torrent engine jobs: --enable-dht=false,
//                       --enable-peer-exchange=false, --bt-enable-lpd=false,
//                       its own RPC port + 32-hex secret, its own session
//                       file, NEVER binds BitTorrent ports (6881-6999) and
//                       never touches dht.dat.
//   2 = MetadataProbe - a dedicated, ephemeral aria2c spawned per magnet
//                       probe Job so a credential-bearing magnet can never
//                       enter a long-lived session file. (Same isolation the
//                       app already enforced via GetProbeEngineAsync.)
public enum Aria2EngineRole
{
    Torrent = 0,
    Http = 1,
    MetadataProbe = 2
}
