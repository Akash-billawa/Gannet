using System.Net;

namespace Gannet.Core.Engine;

public sealed record TorrentValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors);

// Clamps and validates torrent settings before the UI accepts them or before
// an option map is built. Validation is deterministic and side-effect free.
public static class TorrentSettingsValidator
{
    public static TorrentValidationResult Validate(TorrentSettings settings)
    {
        var errors = new List<string>();

        if (settings.MetadataHintTimeoutSeconds < 5 || settings.MetadataHintTimeoutSeconds > 600)
            errors.Add("Metadata hint timeout must be between 5 and 600 seconds.");
        if (settings.MetadataCancelTimeoutSeconds < 30 || settings.MetadataCancelTimeoutSeconds > 3600)
            errors.Add("Metadata cancel timeout must be between 30 and 3600 seconds.");
        if (settings.MetadataHintTimeoutSeconds >= settings.MetadataCancelTimeoutSeconds)
            errors.Add("Metadata hint timeout must be less than the cancel timeout.");

        if (settings.AutoStartSizeLimitBytes < 1)
            errors.Add("Auto-start size limit must be at least 1 byte.");

        if (settings.PortMode == TorrentPortMode.Range)
        {
            if (settings.ListenPortMin < 1024 || settings.ListenPortMin > 65535)
                errors.Add("Listen port minimum must be between 1024 and 65535.");
            if (settings.ListenPortMax < 1024 || settings.ListenPortMax > 65535)
                errors.Add("Listen port maximum must be between 1024 and 65535.");
            if (settings.ListenPortMin > settings.ListenPortMax)
                errors.Add("Listen port minimum cannot be greater than the maximum.");
        }
        else
        {
            if (settings.FixedTcpPort < 1024 || settings.FixedTcpPort > 65535)
                errors.Add("Fixed TCP port must be between 1024 and 65535.");
            if (settings.FixedUdpPort < 1024 || settings.FixedUdpPort > 65535)
                errors.Add("Fixed UDP port must be between 1024 and 65535.");
        }

        if (settings.MaxPeersPerTorrent < 0)
            errors.Add("Max peers per torrent cannot be negative.");
        if (settings.RequestPeerSpeedLimitKbps < 0)
            errors.Add("Request peer speed limit cannot be negative.");
        if (settings.TrackerConnectTimeoutSeconds < 1 || settings.TrackerConnectTimeoutSeconds > 600)
            errors.Add("Tracker connect timeout must be between 1 and 600 seconds.");
        if (settings.MaxOpenFiles < 1)
            errors.Add("Max open files must be at least 1.");
        if (settings.TrackerIntervalSeconds < 0)
            errors.Add("Tracker interval cannot be negative.");
        if (settings.TrackerTimeoutSeconds < 1 || settings.TrackerTimeoutSeconds > 600)
            errors.Add("Tracker response timeout must be between 1 and 600 seconds.");

        if (!string.IsNullOrWhiteSpace(settings.BindInterface)
            && !System.Net.IPAddress.TryParse(settings.BindInterface.Trim(), out _))
            errors.Add("Bind to adapter must be a valid IP address.");

        if (settings.OverallDownloadLimitBytes < 0 || settings.OverallUploadLimitBytes < 0
            || settings.PerTorrentDownloadLimitBytes < 0 || settings.PerTorrentUploadLimitBytes < 0)
            errors.Add("Speed limits cannot be negative.");

        if (settings.ConcurrentTorrents < 0)
            errors.Add("Concurrent torrents cannot be negative.");
        if (settings.StallTimeoutSeconds < 0)
            errors.Add("Stall timeout cannot be negative.");

        if (settings.SeedRatio < 0)
            errors.Add("Seed ratio cannot be negative.");
        if (settings.SeedTimeMinutes < 0)
            errors.Add("Seed time cannot be negative.");

        if (settings.SeedGoal == TorrentSeedGoalMode.UntilRatio && settings.SeedRatio <= 0)
            errors.Add("UntilRatio seeding requires a seed ratio greater than 0.");
        if (settings.SeedGoal == TorrentSeedGoalMode.ForMinutes && settings.SeedTimeMinutes <= 0)
            errors.Add("ForMinutes seeding requires a seed time greater than 0.");
        if (settings.SeedGoal == TorrentSeedGoalMode.RatioOrMinutes
            && (settings.SeedRatio <= 0 || settings.SeedTimeMinutes <= 0))
            errors.Add("RatioOrMinutes seeding requires both a positive ratio and a positive time.");

        if (settings.MetadataUnusedDays < 0)
            errors.Add("Metadata unused days cannot be negative.");
        if (settings.FreeSpaceReserveBytes < 0)
            errors.Add("Free-space reserve cannot be negative.");
        if (settings.ControlFileSaveIntervalSeconds < 0 || settings.ControlFileSaveIntervalSeconds > 600)
            errors.Add("Control-file save interval must be between 0 and 600 seconds.");
        if (settings.DiskCacheMegabytes < 0 || settings.DiskCacheMegabytes > 256)
            errors.Add("Disk cache must be between 0 and 256 MB.");

        // TASK 0.54 (Feature F13 / B7): '*' is a legal wildcard in the
        // Excluded trackers list only (clears every native tracker); the
        // fallback list stays strict.
        foreach (var tracker in TorrentOptionBuilder.ParseTrackers(settings.FallbackTrackers))
        {
            if (!TryParseTracker(tracker, out var reason))
                errors.Add(reason!);
        }
        foreach (var tracker in TorrentOptionBuilder.ParseTrackers(settings.ExcludedTrackers))
        {
            if (string.Equals(tracker, "*", StringComparison.Ordinal)) continue;
            if (!TryParseTracker(tracker, out var reason))
                errors.Add(reason!);
        }

        return new TorrentValidationResult(errors.Count == 0, errors);
    }

    private static bool TryParseTracker(string value, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Tracker entry cannot be empty.";
            return false;
        }
        // Single validation rule, shared with the per-Torrent Add trackers
        // flow and the Settings dialog's inline rejection.
        if (!TorrentTrackers.IsValidAnnounce(value))
        {
            error = value.IndexOfAny([' ', '\t', '\r', '\n', ',']) >= 0
                ? $"Tracker must not contain spaces, commas or control characters: {value}"
                : $"Tracker must be an http, https or udp URI: {value}";
            return false;
        }
        return true;
    }

    public static TorrentSettings Migration(TorrentSettings? legacy)
    {
        var settings = legacy ?? new TorrentSettings();
        // Future migrations go here; v1 is a no-op beyond preserving existing
        // values and filling defaults.
        if (settings.SchemaVersion < 1)
        {
            settings.SchemaVersion = 1;
        }
        return settings;
    }
}