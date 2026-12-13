namespace Gannet.Core.Engine;

/// <summary>
/// Reset support for the Torrents settings page (spec rule 10: every setting
/// and every section has a reset, and "Restore defaults" reproduces today's
/// aria2 arguments byte for byte).
///
/// Resets act on the in-memory working copy only. Persistence happens when the
/// operator presses Save or is discarded by Cancel, consistent with the
/// dialog's existing settings workflow. No default value is invented here:
/// the factory values come straight from <see cref="TorrentSettings"/> property
/// initializers (and the golden option map).
/// </summary>
public static class TorrentSettingsResets
{
    /// <summary>
    /// Singleton factory-default instance. Never mutated; used only to read
    /// the pristine values.
    /// </summary>
    public static readonly TorrentSettings FactoryDefaults = new();

    private static readonly IReadOnlyDictionary<string, string[]> SectionMapInternal =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // Section IDs match the Torrents page section headers.
            ["payload"] = new[]
            {
                nameof(TorrentSettings.TorrentLinksAsPayload),
                nameof(TorrentSettings.AfterMetadataAction),
                nameof(TorrentSettings.AutoStartAfterSelection),
                nameof(TorrentSettings.AutoStartSizeLimitBytes),
                nameof(TorrentSettings.KeepFetchedMetadata),
                nameof(TorrentSettings.ReverifyExistingData),
                nameof(TorrentSettings.FileAllocation),
                nameof(TorrentSettings.AutoFileAllocationByVolume),
            },
            ["network"] = new[]
            {
                nameof(TorrentSettings.PortMode),
                nameof(TorrentSettings.ListenPortMin),
                nameof(TorrentSettings.ListenPortMax),
                nameof(TorrentSettings.FixedTcpPort),
                nameof(TorrentSettings.FixedUdpPort),
                nameof(TorrentSettings.EnableDht),
                nameof(TorrentSettings.EnableDht6),
                nameof(TorrentSettings.EnablePeerExchange),
                nameof(TorrentSettings.EnableLocalPeerDiscovery),
                nameof(TorrentSettings.BindInterface),
                nameof(TorrentSettings.BoundNetworkAdapterId),
                nameof(TorrentSettings.BoundNetworkAdapterName),
                nameof(TorrentSettings.MaxPeersPerTorrent),
                nameof(TorrentSettings.RequestPeerSpeedLimitKbps),
                nameof(TorrentSettings.FallbackTrackers),
                nameof(TorrentSettings.AutoAddPublicTrackers),
                nameof(TorrentSettings.ExcludedTrackers),
                nameof(TorrentSettings.TrackerConnectTimeoutSeconds),
                nameof(TorrentSettings.TrackerTimeoutSeconds),
                nameof(TorrentSettings.TrackerIntervalSeconds),
            },
            ["encryption"] = new[]
            {
                nameof(TorrentSettings.EncryptionMode),
            },
            ["speed"] = new[]
            {
                nameof(TorrentSettings.OverallDownloadLimitBytes),
                nameof(TorrentSettings.OverallUploadLimitBytes),
                nameof(TorrentSettings.PerTorrentUploadLimitBytes),
                nameof(TorrentSettings.PerTorrentDownloadLimitBytes),
                nameof(TorrentSettings.ConcurrentTorrents),
                nameof(TorrentSettings.StallTimeoutSeconds),
                // TASK 0.52 (Feature F11 / B3): Speed schedule - Live scope.
                nameof(TorrentSettings.SpeedScheduleEnabled),
                nameof(TorrentSettings.AlternateOverallDownloadLimitBytes),
                nameof(TorrentSettings.AlternateOverallUploadLimitBytes),
                nameof(TorrentSettings.SpeedScheduleStartMinutes),
                nameof(TorrentSettings.SpeedScheduleEndMinutes),
                nameof(TorrentSettings.SpeedScheduleDays),
            },
            ["seeding"] = new[]
            {
                nameof(TorrentSettings.SeedGoal),
                nameof(TorrentSettings.SeedRatio),
                nameof(TorrentSettings.SeedTimeMinutes),
                nameof(TorrentSettings.PrivateSeedGoal),
                nameof(TorrentSettings.PrivateSeedRatio),
                nameof(TorrentSettings.SeedDetachFromQueue),
                nameof(TorrentSettings.SeedCompletionAction),
            },
            ["advanced"] = new[]
            {
                nameof(TorrentSettings.MaxOpenFiles),
                nameof(TorrentSettings.PreviewPriority),
                nameof(TorrentSettings.DisableIpv6),
                nameof(TorrentSettings.DiskCacheMegabytes),
                nameof(TorrentSettings.MetadataUnusedDays),
                nameof(TorrentSettings.FreeSpaceReserveBytes),
                nameof(TorrentSettings.ControlFileSaveIntervalSeconds),
                nameof(TorrentSettings.DhtRoutingTableFile),
                nameof(TorrentSettings.MetadataHintTimeoutSeconds),
                nameof(TorrentSettings.MetadataCancelTimeoutSeconds),
                nameof(TorrentSettings.TorrentFileFolder),
                nameof(TorrentSettings.MetadataCacheFolder),
                // TASK 0.59 (Feature F18 / C3): watch folder for .torrent files.
                nameof(TorrentSettings.WatchFolderEnabled),
                nameof(TorrentSettings.WatchFolderPath),
            },
        };

    /// <summary>Section IDs and display names, used by the settings page.</summary>
    public static readonly IReadOnlyList<(string Id, string Display)> Sections =
        new (string Id, string Display)[]
        {
            ("payload", "Payload behaviour"),
            ("network", "Network and peers"),
            ("encryption", "Encryption"),
            ("speed", "Speed and queue"),
            ("seeding", "Seeding"),
            ("advanced", "Advanced engine settings"),
        };

    /// <summary>View of the section-to-keys map (copy of the definition).</summary>
    public static IReadOnlyDictionary<string, string[]> SectionKeys => SectionMapInternal;

    /// <summary>
    /// Returns true if the key exists in the catalog at all (user-visible or
    /// engine-internal). Individual resets act on the working copy only.
    /// </summary>
    public static bool TryResetSetting(TorrentSettings working, string key)
    {
        var spec = TorrentSettingsCatalog.All.FirstOrDefault(x => x.Key == key);
        if (spec is null) return false;
        spec.Set(working, spec.Get(FactoryDefaults));
        return true;
    }

    /// <summary>
    /// Applies every setting belonging to a section back to its factory
    /// default; other sections are left untouched.
    /// </summary>
    public static bool TryResetSection(TorrentSettings working, string sectionId)
    {
        if (!SectionMapInternal.TryGetValue(sectionId, out var keys)) return false;
        foreach (var key in keys)
        {
            TryResetSetting(working, key);
        }
        return true;
    }

    /// <summary>Every cataloged torrent setting reset to factory defaults.</summary>
    public static void ResetAll(TorrentSettings working)
    {
        foreach (var spec in TorrentSettingsCatalog.All)
        {
            spec.Set(working, spec.Get(FactoryDefaults));
        }
    }
}
