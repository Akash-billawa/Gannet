namespace Gannet.Core.Engine;

// TASK 0.42 (Feature F1 / A1): deterministic diff detector for the
// Engine-restart apply scope.
//
// Compares two TorrentSettings snapshots (runningEngineBaseline = the
// settings the live aria2c child was started with; candidate = the current
// working/saved settings) and reports whether any Engine-restart scoped
// setting differs. The result drives the staged "Restart engine to
// apply" bar in the Torrents page: the bar must appear if and only if
// RequiresEngineRestart is true.
//
// Scope list is the SPEC's engine-restart scope (spec pages 5, 7, 10-12:
// "Engine restart: aria2 reads these only at launch (ports, DHT, adapter,
// disk cache)"). The three persisted-but-unconsumed storage knobs
// (TorrentFileFolder, MetadataCacheFolder, MetadataUnusedDays) are
// deliberately NOT part of this list: per the spec they are Gannet-scoped
// (and inert in this build), so toggling them can never demand an engine
// restart. The catalog flags them EngineRestart for Reset purposes only.
//
// The comparison is field-exact and deterministic: no hashing, no
// heuristics. Both snapshots are independent clones; nothing here mutates
// either. A null baseline (engine never started) reports no changes:
// there is no running engine to restart, so the caller (settings surface)
// only shows the bar when a baseline exists OR after saving staged values
// while a previous session left a mismatch behind.
public static class TorrentEngineRestartDetector
{
    // Model-property names exactly as they appear on TorrentSettings,
    // so the UI can map the list back to labels deterministically.
    public static readonly string[] EngineRestartKeys =
    {
        nameof(TorrentSettings.PortMode),
        nameof(TorrentSettings.ListenPortMin),
        nameof(TorrentSettings.ListenPortMax),
        nameof(TorrentSettings.FixedTcpPort),
        nameof(TorrentSettings.FixedUdpPort),
        nameof(TorrentSettings.EnableDht),
        nameof(TorrentSettings.EnableDht6),
        nameof(TorrentSettings.BindInterface),
        nameof(TorrentSettings.BoundNetworkAdapterId),
        nameof(TorrentSettings.BoundNetworkAdapterName),
        nameof(TorrentSettings.SeedDetachFromQueue),
        nameof(TorrentSettings.ControlFileSaveIntervalSeconds),
        nameof(TorrentSettings.DiskCacheMegabytes),
        nameof(TorrentSettings.DhtRoutingTableFile),
        nameof(TorrentSettings.DisableIpv6),
    };

    public sealed record Result(bool RequiresEngineRestart, IReadOnlyList<string> ChangedRestartKeys);

    public static Result Detect(TorrentSettings? runningEngineBaseline, TorrentSettings? candidateOrSavedSettings)
    {
        if (runningEngineBaseline is null || candidateOrSavedSettings is null)
        {
            return new Result(false, Array.Empty<string>());
        }

        var changed = new List<string>(EngineRestartKeys.Length);
        foreach (var key in EngineRestartKeys)
        {
            if (!Equals(PropertyValue(runningEngineBaseline, key), PropertyValue(candidateOrSavedSettings, key)))
            {
                changed.Add(key);
            }
        }

        return new Result(changed.Count > 0, changed);
    }

    public static bool RequiresEngineRestart(TorrentSettings? runningEngineBaseline, TorrentSettings? candidateOrSavedSettings)
        => Detect(runningEngineBaseline, candidateOrSavedSettings).RequiresEngineRestart;

    private static object? PropertyValue(TorrentSettings s, string key)
        => key switch
        {
            nameof(TorrentSettings.PortMode) => s.PortMode,
            nameof(TorrentSettings.ListenPortMin) => s.ListenPortMin,
            nameof(TorrentSettings.ListenPortMax) => s.ListenPortMax,
            nameof(TorrentSettings.FixedTcpPort) => s.FixedTcpPort,
            nameof(TorrentSettings.FixedUdpPort) => s.FixedUdpPort,
            nameof(TorrentSettings.EnableDht) => s.EnableDht,
            nameof(TorrentSettings.EnableDht6) => s.EnableDht6,
            nameof(TorrentSettings.BindInterface) => s.BindInterface,
            nameof(TorrentSettings.BoundNetworkAdapterId) => s.BoundNetworkAdapterId,
            nameof(TorrentSettings.BoundNetworkAdapterName) => s.BoundNetworkAdapterName,
            nameof(TorrentSettings.SeedDetachFromQueue) => s.SeedDetachFromQueue,
            nameof(TorrentSettings.ControlFileSaveIntervalSeconds) => s.ControlFileSaveIntervalSeconds,
            nameof(TorrentSettings.DiskCacheMegabytes) => s.DiskCacheMegabytes,
            nameof(TorrentSettings.DhtRoutingTableFile) => s.DhtRoutingTableFile,
            nameof(TorrentSettings.DisableIpv6) => s.DisableIpv6,
            _ => null,
        };
}
