namespace Gannet.Core.Engine;

using System.Text;

// TASK 0.52 (Feature F11 / B3, spec pages 9, 16, 19, 24, 26): the Speed
// schedule day mask, Monday = bit 0 ... Sunday = bit 6, matching
// DateTime.DayOfWeek (Monday=1...Sunday=0 mapping is done by helper
// methods in TorrentSpeedScheduleEvaluator, not here).
[Flags]
public enum TorrentWeekdayMask
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
    Weekdays = 31,
    Weekend = 96,
    All = 127
}

public enum TorrentApplyScope
{
    Live,
    NewTorrents,
    EngineRestart
}

public enum TorrentAfterMetadataAction
{
    Ask,
    LargestOnly,
    AllFiles
}

public enum TorrentVerificationMode
{
    Off,
    OnResume,
    Always
}

public enum TorrentFileAllocationMode
{
    None,
    Prealloc,
    Falloc,
    // TASK 0.48 (Feature F7 / B5, spec page 6): "Auto by volume" (falloc on
    // NTFS, none elsewhere). Appended at the end of the enum so every
    // existing integer assignment (golden field values included) is intact.
    AutoByVolume
}

public enum TorrentEncryptionMode
{
    LegacyAllowed,
    RequireObfuscation,
    RequireEncryptedPayload
}

public enum TorrentSeedGoalMode
{
    NoSeed,
    UntilRatio,
    ForMinutes,
    RatioOrMinutes,
    UntilStopped
}

public enum TorrentCompletionAction
{
    StopAndKeep,
    RemoveAndKeepFiles
}

public enum TorrentPreviewPriority
{
    Off,
    Head,
    Tail,
    HeadAndTail
}

public enum TorrentPortMode
{
    Range,
    Fixed
}

// TASK 0.70: the three aria2 follow-torrent modes. Gannet's factory default
// is PayloadInMemory -> "mem", which is byte-identical to the AT-01 golden
// option map (the legacy bool default true already emitted "mem").
public enum TorrentLinkFollowMode
{
    Payload = 0,          // follow-torrent=true   (download payload, save .torrent)
    TorrentFileOnly = 1,  // follow-torrent=false  (download only the descriptor)
    PayloadInMemory = 2   // follow-torrent=mem    (payload, descriptor kept in memory)
}

public static class TorrentLinkFollowModeExtensions
{
    public static string ToAria2Value(this TorrentLinkFollowMode mode) => mode switch
    {
        TorrentLinkFollowMode.Payload => "true",
        TorrentLinkFollowMode.TorrentFileOnly => "false",
        _ => "mem"
    };
}

public enum TorrentPresetKind
{
    Default,
    Fast,
    PrivateTrackers,
    Seeder,
    Background
}

public sealed class TorrentSettings
{
    public int SchemaVersion { get; set; } = 1;

    // Downloads and metadata
    // TASK 0.70: TorrentLinksAsPayload is retained as a compatibility view of
    // the follow-torrent mode. true covers both payload modes (true / mem);
    // false is the descriptor-only mode.
    public bool TorrentLinksAsPayload
    {
        get => _linkFollowMode != TorrentLinkFollowMode.TorrentFileOnly;
        set
        {
            if (!value) _linkFollowMode = TorrentLinkFollowMode.TorrentFileOnly;
            else if (_linkFollowMode == TorrentLinkFollowMode.TorrentFileOnly)
                _linkFollowMode = TorrentLinkFollowMode.PayloadInMemory;
        }
    }

    // TASK 0.70: three-state follow-torrent selector. Persisted so an explicit
    // Payload ("true") choice survives a restart rather than silently reverting
    // to the golden default. Factory default is PayloadInMemory -> "mem", which
    // keeps AT-01's golden option map byte-identical.
    public TorrentLinkFollowMode LinkFollowMode
    {
        get => _linkFollowMode;
        set => _linkFollowMode = value;
    }
    private TorrentLinkFollowMode _linkFollowMode = TorrentLinkFollowMode.PayloadInMemory;
    public TorrentAfterMetadataAction AfterMetadataAction { get; set; } = TorrentAfterMetadataAction.Ask;
    public bool AutoStartAfterSelection { get; set; } = false;
    public long AutoStartSizeLimitBytes { get; set; } = 2L * 1024 * 1024 * 1024;
    public int MetadataHintTimeoutSeconds { get; set; } = 45;
    public int MetadataCancelTimeoutSeconds { get; set; } = 300;
    public bool KeepFetchedMetadata { get; set; } = true;
    public TorrentVerificationMode ReverifyExistingData { get; set; } = TorrentVerificationMode.OnResume;
    public TorrentFileAllocationMode FileAllocation { get; set; } = TorrentFileAllocationMode.None;
    public bool AutoFileAllocationByVolume { get; set; } = true;

    // Network and peers
    public TorrentPortMode PortMode { get; set; } = TorrentPortMode.Range;
    public int ListenPortMin { get; set; } = 6881;
    public int ListenPortMax { get; set; } = 6999;
    public int FixedTcpPort { get; set; } = 6881;
    public int FixedUdpPort { get; set; } = 6881;

    /// <summary>
    /// Configured listener ports for the swarm glance card. This is the
    /// requested configuration, not a probe of whether the port is reachable.
    /// </summary>
    public string ListenPortSummary() => PortMode == TorrentPortMode.Fixed
        ? $"TCP {FixedTcpPort} · UDP {FixedUdpPort}"
        : $"{ListenPortMin}–{ListenPortMax}";
    public bool EnableDht { get; set; } = true;
    public bool EnableDht6 { get; set; } = false;
    public bool EnablePeerExchange { get; set; } = true;
    public bool EnableLocalPeerDiscovery { get; set; } = false;
    public string BindInterface { get; set; } = "";
    // TASK 0.49 (Feature F8 / B4, spec page 7): the adapter binding stored as
    // an identifier pair (stable GUID + friendly name), alongside the
    // historically-preserved raw-IP `BindInterface` string. Off == "" (golden
    // default untouched; existing persisted settings round-trip unchanged).
    public string BoundNetworkAdapterId { get; set; } = "";
    public string BoundNetworkAdapterName { get; set; } = "";
    public int MaxPeersPerTorrent { get; set; } = 55;
    public int RequestPeerSpeedLimitKbps { get; set; } = 50;
    public string FallbackTrackers { get; set; } = "";
    public string ExcludedTrackers { get; set; } = "";
    // Transparency control for the curated discovery list. Default keeps the
    // long-standing behaviour; turning it off stops both the magnet tr=
    // augmentation and the discovery probe's --bt-tracker injection.
    public bool AutoAddPublicTrackers { get; set; } = true;
    public int TrackerConnectTimeoutSeconds { get; set; } = 60;

    // Encryption
    public TorrentEncryptionMode EncryptionMode { get; set; } = TorrentEncryptionMode.LegacyAllowed;

    // Speed and queue
    public long OverallDownloadLimitBytes { get; set; } = 0;
    public long OverallUploadLimitBytes { get; set; } = 0;
    public long PerTorrentUploadLimitBytes { get; set; } = 0;
    public long PerTorrentDownloadLimitBytes { get; set; } = 0;
    public int ConcurrentTorrents { get; set; } = 0; // 0 = inherit current queue
    public int StallTimeoutSeconds { get; set; } = 0;

    // Seeding
    public TorrentSeedGoalMode SeedGoal { get; set; } = TorrentSeedGoalMode.NoSeed;
    public double SeedRatio { get; set; } = 1.0;
    public double SeedTimeMinutes { get; set; } = 0.0;
    // TASK 0.50 (Feature F9 / B1, spec pages 12-13/24): the separate private-
    // torrents seeding goal used by the Private trackers preset. Public
    // torrents keep SeedGoal; private torrents use PrivateSeedGoal +
    // PrivateSeedRatio when they differ. Factory defaults match public so the
    // golden option maps stay byte-identical.
    public TorrentSeedGoalMode PrivateSeedGoal { get; set; } = TorrentSeedGoalMode.NoSeed;
    public double PrivateSeedRatio { get; set; } = 1.0;
    // TASK 0.50 (Feature F9 / B1): Persisted "<Preset>, modified" state
    // surface. LineSpeedMbps = 0 means unset. These two are UI/preset state,
    // never option-b public keys directly; both are excluded from the
    // New-torrents / Engine-restart detectors (AT-15 / page 19).
    public TorrentPresetKind SelectedPreset { get; set; } = TorrentPresetKind.Default;
    public int LineSpeedMbps { get; set; } = 0;
    // TASK 0.52 (Feature F11 / B3, spec pages 9, 16, 24, 26 OQ-12):
    // Speed schedule. Live scope only (changeGlobalOption with the pair;
    // never a per-torrent key). These six are excluded from the
    // New-torrents / Engine-restart detectors by construction.
    // Alternate limits are KB/s UI-edited whole bytes internally; 0 = Unlimited.
    public bool SpeedScheduleEnabled { get; set; } = false;
    public long AlternateOverallDownloadLimitBytes { get; set; } = 0;
    public long AlternateOverallUploadLimitBytes { get; set; } = 0;
    // Local-time minutes of day (0..1439). Factory: 09:00 -> 17:00 weekdays
    // (Page 9 example).
    public int SpeedScheduleStartMinutes { get; set; } = 9 * 60;
    public int SpeedScheduleEndMinutes { get; set; } = 17 * 60;
    public TorrentWeekdayMask SpeedScheduleDays { get; set; } = TorrentWeekdayMask.All;
    public bool SeedDetachFromQueue { get; set; } = true;
    // TASK 0.67: spec-fidelity name for the same engine-restart setting
    // (--bt-detach-seed-only). Inert alias: ignored by JSON so settings.json
    // and every AT-01 golden map remain byte-identical.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SeedingDoesNotUseQueueSlot
    {
        get => SeedDetachFromQueue;
        set => SeedDetachFromQueue = value;
    }
    public TorrentCompletionAction SeedCompletionAction { get; set; } = TorrentCompletionAction.StopAndKeep;

    // Storage and cleanup
    public string TorrentFileFolder { get; set; } = "";
    public string MetadataCacheFolder { get; set; } = "";
    public int MetadataUnusedDays { get; set; } = 90;
    public long FreeSpaceReserveBytes { get; set; } = 1024L * 1024 * 1024;
    public int ControlFileSaveIntervalSeconds { get; set; } = 60;
    public int DiskCacheMegabytes { get; set; } = 16;
    public string DhtRoutingTableFile { get; set; } = "";
    public int MaxOpenFiles { get; set; } = 100;
    public int TrackerIntervalSeconds { get; set; } = 0;
    public int TrackerTimeoutSeconds { get; set; } = 60;
    public TorrentPreviewPriority PreviewPriority { get; set; } = TorrentPreviewPriority.Off;
    public bool DisableIpv6 { get; set; } = false;

    // TASK 0.59 (Feature F18 / C3): watch folder for .torrent files.
    // Gannet scope (spec page 4 / AT-11): absent from the engine-restart and
    // new-torrents detectors, so toggling these never asks for an engine
    // restart nor an "Apply to running torrents" reconnect. The catalog
    // flags them EngineRestart purely so the reset machinery can read and
    // restore factory values (same pattern as the inert storage knobs).
    public bool WatchFolderEnabled { get; set; } = false;
    public string WatchFolderPath { get; set; } = "";

    public TorrentSettings Clone() => (TorrentSettings)MemberwiseClone();
}

public sealed record TorrentSettingSpec(
    string Key,
    TorrentApplyScope Scope,
    bool PrivateSafe,
    Func<TorrentSettings, object?> Get,
    Action<TorrentSettings, object?> Set,
    Func<TorrentSettings, bool> PresetAffected);

public static class TorrentSettingsCatalog
{
    public static readonly TorrentSettingSpec[] All =
    [
        new(nameof(TorrentSettings.TorrentLinksAsPayload), TorrentApplyScope.NewTorrents, true,
            s => s.TorrentLinksAsPayload, (s, v) => s.TorrentLinksAsPayload = (bool)v!, s => false),
        new(nameof(TorrentSettings.AfterMetadataAction), TorrentApplyScope.NewTorrents, true,
            s => s.AfterMetadataAction, (s, v) => s.AfterMetadataAction = (TorrentAfterMetadataAction)v!, s => false),
        new(nameof(TorrentSettings.AutoStartAfterSelection), TorrentApplyScope.NewTorrents, true,
            s => s.AutoStartAfterSelection, (s, v) => s.AutoStartAfterSelection = (bool)v!, s => false),
        new(nameof(TorrentSettings.AutoStartSizeLimitBytes), TorrentApplyScope.NewTorrents, true,
            s => s.AutoStartSizeLimitBytes, (s, v) => s.AutoStartSizeLimitBytes = (long)v!, s => false),
        new(nameof(TorrentSettings.MetadataHintTimeoutSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.MetadataHintTimeoutSeconds, (s, v) => s.MetadataHintTimeoutSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.MetadataCancelTimeoutSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.MetadataCancelTimeoutSeconds, (s, v) => s.MetadataCancelTimeoutSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.KeepFetchedMetadata), TorrentApplyScope.NewTorrents, true,
            s => s.KeepFetchedMetadata, (s, v) => s.KeepFetchedMetadata = (bool)v!, s => false),
        new(nameof(TorrentSettings.ReverifyExistingData), TorrentApplyScope.NewTorrents, true,
            s => s.ReverifyExistingData, (s, v) => s.ReverifyExistingData = (TorrentVerificationMode)v!, s => false),
        new(nameof(TorrentSettings.FileAllocation), TorrentApplyScope.NewTorrents, true,
            s => s.FileAllocation, (s, v) => s.FileAllocation = (TorrentFileAllocationMode)v!, s => false),
        new(nameof(TorrentSettings.AutoFileAllocationByVolume), TorrentApplyScope.NewTorrents, true,
            s => s.AutoFileAllocationByVolume, (s, v) => s.AutoFileAllocationByVolume = (bool)v!, s => false),
        new(nameof(TorrentSettings.PortMode), TorrentApplyScope.EngineRestart, true,
            s => s.PortMode, (s, v) => s.PortMode = (TorrentPortMode)v!, s => false),
        new(nameof(TorrentSettings.ListenPortMin), TorrentApplyScope.EngineRestart, true,
            s => s.ListenPortMin, (s, v) => s.ListenPortMin = (int)v!, s => false),
        new(nameof(TorrentSettings.ListenPortMax), TorrentApplyScope.EngineRestart, true,
            s => s.ListenPortMax, (s, v) => s.ListenPortMax = (int)v!, s => false),
        new(nameof(TorrentSettings.FixedTcpPort), TorrentApplyScope.EngineRestart, true,
            s => s.FixedTcpPort, (s, v) => s.FixedTcpPort = (int)v!, s => false),
        new(nameof(TorrentSettings.FixedUdpPort), TorrentApplyScope.EngineRestart, true,
            s => s.FixedUdpPort, (s, v) => s.FixedUdpPort = (int)v!, s => false),
        new(nameof(TorrentSettings.EnableDht), TorrentApplyScope.EngineRestart, true,
            s => s.EnableDht, (s, v) => s.EnableDht = (bool)v!, s => false),
        new(nameof(TorrentSettings.EnableDht6), TorrentApplyScope.EngineRestart, true,
            s => s.EnableDht6, (s, v) => s.EnableDht6 = (bool)v!, s => false),
        new(nameof(TorrentSettings.EnablePeerExchange), TorrentApplyScope.NewTorrents, true,
            s => s.EnablePeerExchange, (s, v) => s.EnablePeerExchange = (bool)v!, s => false),
        new(nameof(TorrentSettings.EnableLocalPeerDiscovery), TorrentApplyScope.NewTorrents, true,
            s => s.EnableLocalPeerDiscovery, (s, v) => s.EnableLocalPeerDiscovery = (bool)v!, s => false),
        new(nameof(TorrentSettings.BindInterface), TorrentApplyScope.EngineRestart, true,
            s => s.BindInterface, (s, v) => s.BindInterface = (string)v!, s => false),
        new(nameof(TorrentSettings.BoundNetworkAdapterId), TorrentApplyScope.EngineRestart, true,
            s => s.BoundNetworkAdapterId, (s, v) => s.BoundNetworkAdapterId = (string)v!, s => false),
        new(nameof(TorrentSettings.BoundNetworkAdapterName), TorrentApplyScope.EngineRestart, true,
            s => s.BoundNetworkAdapterName, (s, v) => s.BoundNetworkAdapterName = (string)v!, s => false),
        new(nameof(TorrentSettings.MaxPeersPerTorrent), TorrentApplyScope.Live, true,
            s => s.MaxPeersPerTorrent, (s, v) => s.MaxPeersPerTorrent = (int)v!, s => false),
        new(nameof(TorrentSettings.RequestPeerSpeedLimitKbps), TorrentApplyScope.Live, true,
            s => s.RequestPeerSpeedLimitKbps, (s, v) => s.RequestPeerSpeedLimitKbps = (int)v!, s => false),
        new(nameof(TorrentSettings.FallbackTrackers), TorrentApplyScope.NewTorrents, true,
            s => s.FallbackTrackers, (s, v) => s.FallbackTrackers = (string)v!, s => false),
        new(nameof(TorrentSettings.AutoAddPublicTrackers), TorrentApplyScope.NewTorrents, true,
            s => s.AutoAddPublicTrackers, (s, v) => s.AutoAddPublicTrackers = (bool)v!, s => s.AutoAddPublicTrackers),
        new(nameof(TorrentSettings.ExcludedTrackers), TorrentApplyScope.NewTorrents, true,
            s => s.ExcludedTrackers, (s, v) => s.ExcludedTrackers = (string)v!, s => false),
        new(nameof(TorrentSettings.TrackerConnectTimeoutSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.TrackerConnectTimeoutSeconds, (s, v) => s.TrackerConnectTimeoutSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.EncryptionMode), TorrentApplyScope.NewTorrents, true,
            s => s.EncryptionMode, (s, v) => s.EncryptionMode = (TorrentEncryptionMode)v!, s => false),
        new(nameof(TorrentSettings.OverallDownloadLimitBytes), TorrentApplyScope.Live, true,
            s => s.OverallDownloadLimitBytes, (s, v) => s.OverallDownloadLimitBytes = (long)v!, s => false),
        new(nameof(TorrentSettings.OverallUploadLimitBytes), TorrentApplyScope.Live, true,
            s => s.OverallUploadLimitBytes, (s, v) => s.OverallUploadLimitBytes = (long)v!, s => true),
        // TASK 0.52 (Feature F11 / B3): Live scope - the F11 scheduler pushes
        // only max-overall-download-limit / max-overall-upload-limit through
        // aria2.changeGlobalOption. Never EngineRestart / NewTorrents.
        new(nameof(TorrentSettings.SpeedScheduleEnabled), TorrentApplyScope.Live, true,
            s => s.SpeedScheduleEnabled, (s, v) => s.SpeedScheduleEnabled = (bool)v!, s => false),
        new(nameof(TorrentSettings.AlternateOverallDownloadLimitBytes), TorrentApplyScope.Live, true,
            s => s.AlternateOverallDownloadLimitBytes, (s, v) => s.AlternateOverallDownloadLimitBytes = (long)v!, s => false),
        new(nameof(TorrentSettings.AlternateOverallUploadLimitBytes), TorrentApplyScope.Live, true,
            s => s.AlternateOverallUploadLimitBytes, (s, v) => s.AlternateOverallUploadLimitBytes = (long)v!, s => false),
        new(nameof(TorrentSettings.SpeedScheduleStartMinutes), TorrentApplyScope.Live, true,
            s => s.SpeedScheduleStartMinutes, (s, v) => s.SpeedScheduleStartMinutes = Math.Clamp((int)v!, 0, 1439), s => false),
        new(nameof(TorrentSettings.SpeedScheduleEndMinutes), TorrentApplyScope.Live, true,
            s => s.SpeedScheduleEndMinutes, (s, v) => s.SpeedScheduleEndMinutes = Math.Clamp((int)v!, 0, 1439), s => false),
        new(nameof(TorrentSettings.SpeedScheduleDays), TorrentApplyScope.Live, true,
            s => s.SpeedScheduleDays, (s, v) => s.SpeedScheduleDays = (TorrentWeekdayMask)v!, s => false),
        new(nameof(TorrentSettings.PerTorrentUploadLimitBytes), TorrentApplyScope.Live, true,
            s => s.PerTorrentUploadLimitBytes, (s, v) => s.PerTorrentUploadLimitBytes = (long)v!, s => true),
        new(nameof(TorrentSettings.PerTorrentDownloadLimitBytes), TorrentApplyScope.Live, true,
            s => s.PerTorrentDownloadLimitBytes, (s, v) => s.PerTorrentDownloadLimitBytes = (long)v!, s => true),
        new(nameof(TorrentSettings.ConcurrentTorrents), TorrentApplyScope.Live, true,
            s => s.ConcurrentTorrents, (s, v) => s.ConcurrentTorrents = (int)v!, s => false),
        new(nameof(TorrentSettings.StallTimeoutSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.StallTimeoutSeconds, (s, v) => s.StallTimeoutSeconds = (int)v!, s => true),
        new(nameof(TorrentSettings.SeedGoal), TorrentApplyScope.NewTorrents, true,
            s => s.SeedGoal, (s, v) => s.SeedGoal = (TorrentSeedGoalMode)v!, s => true),
        new(nameof(TorrentSettings.SeedRatio), TorrentApplyScope.NewTorrents, true,
            s => s.SeedRatio, (s, v) => s.SeedRatio = (double)v!, s => true),
        new(nameof(TorrentSettings.SeedTimeMinutes), TorrentApplyScope.NewTorrents, true,
            s => s.SeedTimeMinutes, (s, v) => s.SeedTimeMinutes = (double)v!, s => true),
        new(nameof(TorrentSettings.PrivateSeedGoal), TorrentApplyScope.NewTorrents, true,
            s => s.PrivateSeedGoal, (s, v) => s.PrivateSeedGoal = (TorrentSeedGoalMode)v!, s => true),
        new(nameof(TorrentSettings.PrivateSeedRatio), TorrentApplyScope.NewTorrents, true,
            s => s.PrivateSeedRatio, (s, v) => s.PrivateSeedRatio = (double)v!, s => true),
        new(nameof(TorrentSettings.SeedDetachFromQueue), TorrentApplyScope.EngineRestart, true,
            s => s.SeedDetachFromQueue, (s, v) => s.SeedDetachFromQueue = (bool)v!, s => false),
        new(nameof(TorrentSettings.SeedCompletionAction), TorrentApplyScope.NewTorrents, true,
            s => s.SeedCompletionAction, (s, v) => s.SeedCompletionAction = (TorrentCompletionAction)v!, s => false),
        new(nameof(TorrentSettings.TorrentFileFolder), TorrentApplyScope.EngineRestart, true,
            s => s.TorrentFileFolder, (s, v) => s.TorrentFileFolder = (string)v!, s => false),
        new(nameof(TorrentSettings.MetadataCacheFolder), TorrentApplyScope.EngineRestart, true,
            s => s.MetadataCacheFolder, (s, v) => s.MetadataCacheFolder = (string)v!, s => false),
        new(nameof(TorrentSettings.MetadataUnusedDays), TorrentApplyScope.EngineRestart, true,
            s => s.MetadataUnusedDays, (s, v) => s.MetadataUnusedDays = (int)v!, s => false),
        new(nameof(TorrentSettings.FreeSpaceReserveBytes), TorrentApplyScope.NewTorrents, true,
            s => s.FreeSpaceReserveBytes, (s, v) => s.FreeSpaceReserveBytes = (long)v!, s => false),
        new(nameof(TorrentSettings.ControlFileSaveIntervalSeconds), TorrentApplyScope.EngineRestart, true,
            s => s.ControlFileSaveIntervalSeconds, (s, v) => s.ControlFileSaveIntervalSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.DiskCacheMegabytes), TorrentApplyScope.EngineRestart, true,
            s => s.DiskCacheMegabytes, (s, v) => s.DiskCacheMegabytes = (int)v!, s => false),
        new(nameof(TorrentSettings.DhtRoutingTableFile), TorrentApplyScope.EngineRestart, true,
            s => s.DhtRoutingTableFile, (s, v) => s.DhtRoutingTableFile = (string)v!, s => false),
        new(nameof(TorrentSettings.MaxOpenFiles), TorrentApplyScope.Live, true,
            s => s.MaxOpenFiles, (s, v) => s.MaxOpenFiles = (int)v!, s => false),
        new(nameof(TorrentSettings.TrackerIntervalSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.TrackerIntervalSeconds, (s, v) => s.TrackerIntervalSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.TrackerTimeoutSeconds), TorrentApplyScope.NewTorrents, true,
            s => s.TrackerTimeoutSeconds, (s, v) => s.TrackerTimeoutSeconds = (int)v!, s => false),
        new(nameof(TorrentSettings.PreviewPriority), TorrentApplyScope.NewTorrents, true,
            s => s.PreviewPriority, (s, v) => s.PreviewPriority = (TorrentPreviewPriority)v!, s => false),
        new(nameof(TorrentSettings.DisableIpv6), TorrentApplyScope.EngineRestart, true,
            s => s.DisableIpv6, (s, v) => s.DisableIpv6 = (bool)v!, s => false),
        // TASK 0.59 (Feature F18 / C3): Gannet scope; EngineRestart flag is
        // reset-only (see the restart detector note for the storage knobs).
        new(nameof(TorrentSettings.WatchFolderEnabled), TorrentApplyScope.EngineRestart, true,
            s => s.WatchFolderEnabled, (s, v) => s.WatchFolderEnabled = (bool)v!, s => false),
        new(nameof(TorrentSettings.WatchFolderPath), TorrentApplyScope.EngineRestart, true,
            s => s.WatchFolderPath, (s, v) => s.WatchFolderPath = (string)v!, s => false)
    ];

    public static TorrentSettingSpec Get(string key) =>
        All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.Ordinal))
        ?? throw new ArgumentException($"Unknown torrent setting: {key}");
}