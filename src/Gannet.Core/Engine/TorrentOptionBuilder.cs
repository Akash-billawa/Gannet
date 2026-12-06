using System.Text;

namespace Gannet.Core.Engine;

// Turns an ordered TorrentSettings instance into an ordered aria2 option map.
// The builder is deliberately pure and deterministic: no files, no network,
// no shell string. An "omit" value is represented by the absence of the key.
public static class TorrentOptionBuilder
{
    public sealed record Result(
        IReadOnlyDictionary<string, string> Options,
        IReadOnlyList<string> ValidationErrors);

    public static Result Build(TorrentSettings settings, bool isPrivateTorrent = false,
        IFilesystemInspector? inspector = null, string? targetDirectory = null,
        Aria2EngineCapabilities? capabilities = null,
        TorrentPerTorrentOverrides? overrides = null)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string>();

        // Download behaviour: payload vs descriptor.
        options["follow-torrent"] = settings.LinkFollowMode.ToAria2Value();
        options["bt-save-metadata"] = settings.KeepFetchedMetadata ? "true" : "false";

        // Re-verification: the setting is applied by the caller when a job
        // starts with data already on disk; only Always emits it here.
        if (settings.ReverifyExistingData == TorrentVerificationMode.Always)
        {
            options["check-integrity"] = "true";
        }

        // File allocation: auto by volume chooses by the target volume's
        // format and the bundled binary's probed capabilities (falloc on NTFS
        // when supported, otherwise none); otherwise honour the explicit mode,
        // degrading falloc/trunc to none when the bundled binary reports it
        // cannot perform that method (so aria2 never receives an option it
        // does not accept).
        options["file-allocation"] = ResolveFileAllocation(
            settings, targetDirectory, inspector, capabilities);

        // Network: ports and discovery.
        if (settings.PortMode == TorrentPortMode.Range)
        {
            var range = $"{settings.ListenPortMin}-{settings.ListenPortMax}";
            options["listen-port"] = range;
            options["dht-listen-port"] = range;
        }
        else
        {
            options["listen-port"] = settings.FixedTcpPort.ToString();
            options["dht-listen-port"] = settings.FixedUdpPort.ToString();
        }

        options["enable-dht"] = settings.EnableDht ? "true" : "false";
        options["enable-dht6"] = settings.EnableDht6 ? "true" : "false";
        options["enable-peer-exchange"] = settings.EnablePeerExchange ? "true" : "false";
        options["bt-enable-lpd"] = settings.EnableLocalPeerDiscovery ? "true" : "false";
        // Belt-and-braces: if the ROBUST global switch is enabled but the
        // row is flagged private, the row wins — private torrents never
        // talk DHT/PEX/LPD, regardless of global settings.
        if (isPrivateTorrent)
        {
            options["enable-dht"] = "false";
            options["enable-dht6"] = "false";
            options["enable-peer-exchange"] = "false";
            options["bt-enable-lpd"] = "false";
        }
        options["bt-max-open-files"] = settings.MaxOpenFiles.ToString();
        if (settings.TrackerIntervalSeconds > 0)
        {
            options["bt-tracker-interval"] = settings.TrackerIntervalSeconds.ToString();
        }
        options["bt-tracker-timeout"] = settings.TrackerTimeoutSeconds.ToString();
        if (settings.PreviewPriority != TorrentPreviewPriority.Off)
        {
            var previewParts = new List<string>();
            if (settings.PreviewPriority is TorrentPreviewPriority.Head or TorrentPreviewPriority.HeadAndTail)
                previewParts.Add("head=1M");
            if (settings.PreviewPriority is TorrentPreviewPriority.Tail or TorrentPreviewPriority.HeadAndTail)
                previewParts.Add("tail=1M");
            options["bt-prioritize-piece"] = string.Join(",", previewParts);
        }
        if (settings.DisableIpv6)
        {
            options["disable-ipv6"] = "true";
        }

        if (!string.IsNullOrWhiteSpace(settings.BindInterface))
        {
            options["interface"] = settings.BindInterface.Trim();
        }

        // Private torrents must not receive Gannet-injected trackers. aria2
        // itself also disables DHT/PEX/LPD for private torrents; the option
        // map stays honest and sends nothing extra.
        if (!isPrivateTorrent)
        {
            var fallbacks = ParseTrackers(settings.FallbackTrackers).ToList();
            if (fallbacks.Count > 0)
            {
                options["bt-tracker"] = string.Join(",", fallbacks);
            }

            var excluded = ParseTrackers(settings.ExcludedTrackers).ToList();
            if (excluded.Count > 0)
            {
                options["bt-exclude-tracker"] = string.Join(",", excluded);
            }
        }

        // Encryption: one of three modes.
        switch (settings.EncryptionMode)
        {
            case TorrentEncryptionMode.LegacyAllowed:
                options["bt-require-crypto"] = "false";
                options["bt-min-crypto-level"] = "plain";
                break;
            case TorrentEncryptionMode.RequireObfuscation:
                options["bt-require-crypto"] = "true";
                options["bt-min-crypto-level"] = "plain";
                break;
            case TorrentEncryptionMode.RequireEncryptedPayload:
                options["bt-require-crypto"] = "true";
                options["bt-min-crypto-level"] = "arc4";
                break;
        }

        // Speed and queue: 0 means unlimited, which aria2 also treats as
        // unset. We still emit 0 explicitly so the semantics are explicit.
        options["max-overall-download-limit"] = settings.OverallDownloadLimitBytes.ToString();
        options["max-overall-upload-limit"] = settings.OverallUploadLimitBytes.ToString();
        options["max-upload-limit"] = settings.PerTorrentUploadLimitBytes.ToString();
        options["max-download-limit"] = settings.PerTorrentDownloadLimitBytes.ToString();
        options["bt-max-peers"] = settings.MaxPeersPerTorrent.ToString();
        options["bt-request-peer-speed-limit"] = $"{settings.RequestPeerSpeedLimitKbps}K";
        options["bt-tracker-connect-timeout"] = settings.TrackerConnectTimeoutSeconds.ToString();

        if (settings.StallTimeoutSeconds > 0)
        {
            options["bt-stop-timeout"] = settings.StallTimeoutSeconds.ToString();
        }

        if (settings.ConcurrentTorrents > 0)
        {
            options["max-concurrent-downloads"] = settings.ConcurrentTorrents.ToString();
        }

        // Seeding: omission vs zero is significant. NoSeed sends seed-time=0
        // (stop after 0 minutes = never seed); ForMinutes sends a positive
        // seed-time (and seed-ratio=0.0 so the ratio limit does not stop it
        // first); UntilRatio omits seed-time; UntilStopped omits seed-time
        // and sends seed-ratio=0.0. aria2 stops seeding when ANY bound is
        // met - a zero time bound would erase both seed modes.
        //
        // TASK 0.50 (Feature F9 / B1): torrents flagged private use the
        // private seed goal (PrivateSeedGoal / PrivateSeedRatio) whenever it
        // differs from the public one - this is the Private trackers preset
        // (public = Don't seed, private = Until ratio 1.0). The golden
        // default (PrivateSeedGoal == SeedGoal) is completely unchanged.
        var usePrivateSeed = isPrivateTorrent
            && settings.PrivateSeedGoal != settings.SeedGoal
            && settings.PrivateSeedGoal == TorrentSeedGoalMode.UntilRatio;
        var seedGoal = usePrivateSeed ? settings.PrivateSeedGoal : settings.SeedGoal;
        var seedRatio = usePrivateSeed ? settings.PrivateSeedRatio : settings.SeedRatio;
        var seedTime = settings.SeedTimeMinutes;

        switch (seedGoal)
        {
            case TorrentSeedGoalMode.NoSeed:
                options["seed-time"] = "0";
                break;
            case TorrentSeedGoalMode.UntilRatio:
                if (seedRatio <= 0)
                {
                    errors.Add("SeedRatio must be greater than 0 for UntilRatio.");
                }
                options["seed-ratio"] = FormatDouble(seedRatio);
                // Omission vs zero is significant: aria2 ends seeding when
                // ANY bound is met, so seed-time=0 would delete the mode
                // (seeding until stopped by the ratio never happens). Omit
                // seed-time entirely for a time-unlimited ratio seed.
                break;
            case TorrentSeedGoalMode.ForMinutes:
                if (seedTime <= 0)
                {
                    errors.Add("SeedTimeMinutes must be greater than 0 for ForMinutes.");
                }
                options["seed-time"] = FormatSeedTimeMinutes(seedTime);
                options["seed-ratio"] = "0.0";
                break;
            case TorrentSeedGoalMode.RatioOrMinutes:
                if (seedRatio <= 0 || seedTime <= 0)
                {
                    errors.Add("SeedRatio and SeedTimeMinutes must both be greater than 0 for RatioOrMinutes.");
                }
                options["seed-ratio"] = FormatDouble(seedRatio);
                options["seed-time"] = FormatSeedTimeMinutes(seedTime);
                break;
            case TorrentSeedGoalMode.UntilStopped:
                options["seed-ratio"] = "0.0";
                // Omission vs zero is significant: aria2 ends seeding when
                // ANY bound is met, so seed-time=0 would degrade this mode
                // to "Don't seed". Omit seed-time entirely.
                break;
        }

        options["bt-detach-seed-only"] = settings.SeedDetachFromQueue ? "true" : "false";
        options["auto-save-interval"] = settings.ControlFileSaveIntervalSeconds.ToString();
        options["disk-cache"] = settings.DiskCacheMegabytes.ToString();

        // TASK 0.51 (Feature F10 / B2): per-torrent overrides. Deterministic
        // merge order: global TorrentSettings first (everything built above),
        // then any explicitly-set per-torrent slot overrides it. The
        // private-tracker lock invariant is enforced here: no override slot
        // can smuggle bt-tracker / bt-exclude-tracker onto a private job.
        if (overrides is not null)
        {
            if (overrides.UploadLimitBytes is { } up)
                options["max-upload-limit"] = Math.Max(0, up).ToString();
            if (overrides.DownloadLimitBytes is { } down)
                options["max-download-limit"] = Math.Max(0, down).ToString();
            if (overrides.MaxPeers is { } maxPeers)
                options["bt-max-peers"] = Math.Max(1, maxPeers).ToString();

            if (overrides.SeedGoal is { } overrideSeedGoal)
            {
                switch (overrideSeedGoal)
                {
                    case TorrentSeedGoalMode.NoSeed:
                        options["seed-time"] = "0";
                        options.Remove("seed-ratio");
                        break;
                    case TorrentSeedGoalMode.UntilRatio:
                        if (overrides.SeedRatio is > 0) options["seed-ratio"] = FormatDouble(overrides.SeedRatio.Value);
                        options.Remove("seed-time");
                        break;
                    case TorrentSeedGoalMode.ForMinutes:
                        if (overrides.SeedTimeMinutes is > 0) options["seed-time"] = FormatSeedTimeMinutes(overrides.SeedTimeMinutes.Value);
                        options["seed-ratio"] = "0.0";
                        break;
                    case TorrentSeedGoalMode.RatioOrMinutes:
                        if (overrides.SeedRatio is > 0) options["seed-ratio"] = FormatDouble(overrides.SeedRatio.Value);
                        if (overrides.SeedTimeMinutes is > 0) options["seed-time"] = FormatSeedTimeMinutes(overrides.SeedTimeMinutes.Value);
                        break;
                    case TorrentSeedGoalMode.UntilStopped:
                        options["seed-ratio"] = "0.0";
                        options.Remove("seed-time");
                        break;
                }
            }

            if (!isPrivateTorrent)
            {
                // F2 per-torrent discovery: explicit row values win over the
                // global switches; null keeps the global value built above.
                if (overrides.EnablePeerExchange is { } pex)
                    options["enable-peer-exchange"] = pex ? "true" : "false";
                if (overrides.EnableLocalPeerDiscovery is { } lpd)
                    options["bt-enable-lpd"] = lpd ? "true" : "false";

                if (overrides.AdditionalTrackers is { } add)
                    options["bt-tracker"] = string.Join(",", add);
                if (overrides.ExcludedTrackers is { } excl)
                    options["bt-exclude-tracker"] = string.Join(",", excl);
            }
            else
            {
                // Private invariant: never emit (and remove from the map if a
                // global leaked them — belt-and-braces). Rediscovery overrides
                // are locked for private rows and must never re-enable them.
                options.Remove("bt-tracker");
                options.Remove("bt-exclude-tracker");
                options["enable-peer-exchange"] = "false";
                options["bt-enable-lpd"] = "false";
            }

            if (overrides.SelectedFileIndices is { Count: > 0 } sel)
                options["select-file"] = string.Join(",", sel);

            // TASK 0.87 (F6): an explicit controller value wins; the legacy
            // bool path is unchanged for existing rows/store files.
            if (!string.IsNullOrWhiteSpace(overrides.PiecePriorityValue))
                options["bt-prioritize-piece"] = overrides.PiecePriorityValue;
            else if (overrides.PreviewPriority is { } preview)
                options["bt-prioritize-piece"] = preview ? "head=1M,tail=1M" : "";

            if (overrides.DeleteUnselectedFiles is { } deleteUnselected)
                options["bt-remove-unselected-file"] = deleteUnselected ? "true" : "false";
        }

        return new Result(options, errors);
    }

    // TASK 0.48 (Feature F7 / B5, spec page 6): resolves "file-allocation".
    //
    // Auto by volume: the TARGET download directory's volume is inspected via
    // the injected IFilesystemInspector seam; "falloc" is emitted only when
    // the volume is NTFS (case-insensitive) AND the one-time startup probe
    // confirms the bundled aria2c.exe accepts falloc. Everything else ->
    // "none".
    //
    // Explicit Falloc: honoured only when the capability probe confirms falloc
    // is supported; otherwise degraded/clamped to "none" (the bundled binary
    // may physically lack an NTFS-extent or posix_fallocate path - it then
    // errors on the option and rejects the job).
    private static string ResolveFileAllocation(
        TorrentSettings settings,
        string? targetDirectory,
        IFilesystemInspector? inspector,
        Aria2EngineCapabilities? capabilities)
    {
        var autoByVolume = settings.AutoFileAllocationByVolume
            || settings.FileAllocation == TorrentFileAllocationMode.AutoByVolume;
        if (autoByVolume)
        {
            var ntfs = false;
            try
            {
                var drive = inspector ?? new DriveInfoFilesystemInspector();
                if (!string.IsNullOrWhiteSpace(targetDirectory))
                {
                    var info = drive.Probe(targetDirectory);
                    ntfs = info is not null
                        && string.Equals(info.Value.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { ntfs = false; }

            var fallocConfirmed = capabilities?.SupportsFileAllocation("falloc") == true;
            return (ntfs && fallocConfirmed) ? "falloc" : "none";
        }

        var explicitValue = settings.FileAllocation switch
        {
            TorrentFileAllocationMode.None => "none",
            TorrentFileAllocationMode.Prealloc => "prealloc",
            TorrentFileAllocationMode.Falloc => "falloc",
            TorrentFileAllocationMode.AutoByVolume => "none", // defensive; handled above
            _ => "none"
        };
        if (capabilities is not null
            && explicitValue is "falloc" or "trunc"
            && !capabilities.SupportsFileAllocation(explicitValue))
        {
            return "none";
        }
        return explicitValue;
    }

    public static IEnumerable<string> ParseTrackers(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        foreach (var raw in text.Split([','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!string.IsNullOrWhiteSpace(raw)) yield return raw;
        }
    }

    // TASK 0.67: seed-time accepts FRACTIONAL minutes (0.5 => 30 s). Whole
    // numbers must keep the exact legacy spelling ("4320", "10", "30") so
    // every AT-01 golden option map stays byte-identical; only fractional
    // values use a decimal point. NaN/Infinity/negative clamp to 0.
    public static string FormatSeedTimeMinutes(double minutes)
    {
        if (double.IsNaN(minutes) || double.IsInfinity(minutes) || minutes < 0) minutes = 0;
        if (Math.Abs(minutes - Math.Round(minutes)) < 1e-9)
            return ((long)minutes).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return minutes.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string FormatDouble(double value) =>
        value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}