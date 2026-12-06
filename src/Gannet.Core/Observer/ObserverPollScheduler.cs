using System;
using Gannet.Core.Engine;

namespace Gannet.Core.Observer;

// TASK 0.72 (Phase B): poll tier selection from T0.71's TorrentObserverSizingBudget.
// Active 1500 ms / idle 5000 ms. Narrow keys only - no bitfield, no getPeers.
public sealed class ObserverPollScheduler
{
    public string[] NarrowKeys { get; } =
    {
        "gid","status","totalLength","completedLength","downloadSpeed","uploadSpeed",
        "connections","numSeeders","seeder","errorCode","errorMessage","dir",
        "verifiedLength","verifyIntegrityPending"
    };

    public int TierMs(bool anyActive)
        => anyActive ? TorrentObserverSizingBudget.ActivePollIntervalMs
                     : TorrentObserverSizingBudget.IdlePollIntervalMs;

    public bool RequestsForbiddenKey(string key)
        => string.Equals(key, "bitfield", StringComparison.OrdinalIgnoreCase)
        || string.Equals(key, "getPeers", StringComparison.OrdinalIgnoreCase)
        || string.Equals(key, "files", StringComparison.OrdinalIgnoreCase);
}
