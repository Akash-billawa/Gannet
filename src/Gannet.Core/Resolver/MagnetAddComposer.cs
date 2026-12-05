using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R2): builds the aria2 option set for the METADATA phase of a
// magnet add. Pure and deterministic. Ordering/safety contracts from §2:
// pause-metadata + bt-save-metadata + explicit bt-stop-timeout + dir pinned at
// add + explicit seed ratio (never aria2's implicit 1) + no remove-control-file.
public sealed record MagnetAddPlan(
    IReadOnlyDictionary<string, string> Options,
    string Dir,
    bool ForcedDiskForMem,
    string? DeviationReason,
    IReadOnlyList<string> Errors)
{
    public string FollowTorrentValue => Options.TryGetValue("follow-torrent", out var v) ? v : "mem";
}

public static class MagnetAddComposer
{
    public const int DefaultBtStopTimeoutSeconds = 600;

    // The only options the resolver is allowed to emit (unknown keys are
    // rejected — DP-73 "RejectsUnknownOption").
    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "dir", "bt-save-metadata", "pause-metadata", "bt-stop-timeout", "follow-torrent",
        "seed-ratio", "seed-time", "bt-load-saved-metadata", "bt-metadata-only",
        "enable-dht", "enable-peer-exchange", "max-connection-per-server"
    };

    public static MagnetAddPlan Compose(
        string dir,
        TorrentLinkFollowMode requestedMode,
        bool cacheExistsAndVerifies,
        int btStopTimeoutSeconds = DefaultBtStopTimeoutSeconds,
        string seedRatio = "0.0",
        string? seedTime = null,
        bool btLoadSavedMetadata = true,
        IReadOnlyDictionary<string, string>? extra = null)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string>();
        bool forcedDisk = false;
        string? deviation = null;

        options["dir"] = dir;
        options["bt-save-metadata"] = "true";
        options["pause-metadata"] = "true";
        options["bt-stop-timeout"] = Math.Max(1, btStopTimeoutSeconds).ToString();

        // §2.4 / D-73-01: when the user chose mem and no verified cache row
        // exists, force a disk-backed metadata phase so bytes can be copied,
        // then journal the clean-after-copy deviation.
        var effectiveMode = requestedMode;
        if (requestedMode == TorrentLinkFollowMode.PayloadInMemory && !cacheExistsAndVerifies)
        {
            effectiveMode = TorrentLinkFollowMode.Payload; // follow-torrent=true (forced disk)
            forcedDisk = true;
            deviation = "user_mode_mem_no_verified_cache_forced_disk_for_metadata_phase";
        }
        options["follow-torrent"] = effectiveMode.ToAria2Value();

        // Explicit seed options: never rely on aria2's implicit seed-ratio=1.
        options["seed-ratio"] = string.IsNullOrWhiteSpace(seedRatio) ? "0.0" : seedRatio;
        if (seedTime is not null) options["seed-time"] = seedTime;

        options["bt-load-saved-metadata"] = btLoadSavedMetadata ? "true" : "false";

        if (extra is not null)
        {
            foreach (var (k, v) in extra)
            {
                if (!AllowedKeys.Contains(k)) { errors.Add("unknown-option:" + k); continue; }
                options[k] = v;
            }
        }

        // Invariant: never emit remove-control-file (would orphan metadata).
        options.Remove("remove-control-file");

        return new MagnetAddPlan(options, dir, forcedDisk, deviation, errors);
    }

    public static bool IsKnownOption(string key) => AllowedKeys.Contains(key);
}
