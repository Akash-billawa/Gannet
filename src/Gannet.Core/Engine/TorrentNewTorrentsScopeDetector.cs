namespace Gannet.Core.Engine;

// TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope):
// deterministic diff detector for the New-torrents apply scope.
//
// Compares two TorrentSettings snapshots (savedBaseline = the settings the
// last Save persisted; workingSettings = the settings the user is editing or
// about to save) and reports whether any New-torrents-scoped setting
// differs. The result drives the staged "Apply to running torrents" bar in
// the Torrents page: the bar is visible if and only if HasNewTorrentsChanges
// is true, and the counter shows how many running torrents keep their own
// value while the user decides whether to reconnect them.
//
// Scope list = every TorrentSettings property flagged with
// TorrentApplyScope.NewTorrents in the Reset catalog (verified 2026-11-15).
// The Engine-restart scope is deliberately excluded (separate bar; F1) and
// the Live scope is deliberately excluded (changeGlobalOption/changeOption;
// 0.38).
//
// Field-exact and deterministic; nothing here mutates either snapshot.
public static class TorrentNewTorrentsScopeDetector
{
    public static readonly string[] NewTorrentsKeys =
    {
        nameof(TorrentSettings.TorrentLinksAsPayload),
        nameof(TorrentSettings.AfterMetadataAction),
        nameof(TorrentSettings.AutoStartAfterSelection),
        nameof(TorrentSettings.AutoStartSizeLimitBytes),
        nameof(TorrentSettings.MetadataHintTimeoutSeconds),
        nameof(TorrentSettings.MetadataCancelTimeoutSeconds),
        nameof(TorrentSettings.KeepFetchedMetadata),
        nameof(TorrentSettings.ReverifyExistingData),
        nameof(TorrentSettings.FileAllocation),
        nameof(TorrentSettings.AutoFileAllocationByVolume),
        nameof(TorrentSettings.EnablePeerExchange),
        nameof(TorrentSettings.EnableLocalPeerDiscovery),
        nameof(TorrentSettings.FallbackTrackers),
        nameof(TorrentSettings.ExcludedTrackers),
        nameof(TorrentSettings.TrackerConnectTimeoutSeconds),
        nameof(TorrentSettings.EncryptionMode),
        nameof(TorrentSettings.StallTimeoutSeconds),
        nameof(TorrentSettings.SeedGoal),
        nameof(TorrentSettings.SeedRatio),
        nameof(TorrentSettings.SeedTimeMinutes),
        nameof(TorrentSettings.PrivateSeedGoal),
        nameof(TorrentSettings.PrivateSeedRatio),
        nameof(TorrentSettings.SeedCompletionAction),
        nameof(TorrentSettings.FreeSpaceReserveBytes),
        nameof(TorrentSettings.TrackerIntervalSeconds),
        nameof(TorrentSettings.TrackerTimeoutSeconds),
        nameof(TorrentSettings.PreviewPriority),
    };

    public sealed record Result(bool HasNewTorrentsChanges, IReadOnlyList<string> ChangedNewTorrentsKeys);

    public static Result Detect(TorrentSettings? savedBaseline, TorrentSettings? workingSettings)
    {
        if (savedBaseline is null || workingSettings is null)
        {
            return new Result(false, Array.Empty<string>());
        }

        var changed = new List<string>(NewTorrentsKeys.Length);
        foreach (var key in NewTorrentsKeys)
        {
            if (!Equals(PropertyValue(savedBaseline, key), PropertyValue(workingSettings, key)))
            {
                changed.Add(key);
            }
        }

        return new Result(changed.Count > 0, changed);
    }

    public static bool HasNewTorrentsChanges(TorrentSettings? savedBaseline, TorrentSettings? workingSettings)
        => Detect(savedBaseline, workingSettings).HasNewTorrentsChanges;

    private static object? PropertyValue(TorrentSettings s, string key)
        => key switch
        {
            nameof(TorrentSettings.TorrentLinksAsPayload) => s.TorrentLinksAsPayload,
            nameof(TorrentSettings.AfterMetadataAction) => s.AfterMetadataAction,
            nameof(TorrentSettings.AutoStartAfterSelection) => s.AutoStartAfterSelection,
            nameof(TorrentSettings.AutoStartSizeLimitBytes) => s.AutoStartSizeLimitBytes,
            nameof(TorrentSettings.MetadataHintTimeoutSeconds) => s.MetadataHintTimeoutSeconds,
            nameof(TorrentSettings.MetadataCancelTimeoutSeconds) => s.MetadataCancelTimeoutSeconds,
            nameof(TorrentSettings.KeepFetchedMetadata) => s.KeepFetchedMetadata,
            nameof(TorrentSettings.ReverifyExistingData) => s.ReverifyExistingData,
            nameof(TorrentSettings.FileAllocation) => s.FileAllocation,
            nameof(TorrentSettings.AutoFileAllocationByVolume) => s.AutoFileAllocationByVolume,
            nameof(TorrentSettings.EnablePeerExchange) => s.EnablePeerExchange,
            nameof(TorrentSettings.EnableLocalPeerDiscovery) => s.EnableLocalPeerDiscovery,
            nameof(TorrentSettings.FallbackTrackers) => s.FallbackTrackers,
            nameof(TorrentSettings.ExcludedTrackers) => s.ExcludedTrackers,
            nameof(TorrentSettings.TrackerConnectTimeoutSeconds) => s.TrackerConnectTimeoutSeconds,
            nameof(TorrentSettings.EncryptionMode) => s.EncryptionMode,
            nameof(TorrentSettings.StallTimeoutSeconds) => s.StallTimeoutSeconds,
            nameof(TorrentSettings.SeedGoal) => s.SeedGoal,
            nameof(TorrentSettings.SeedRatio) => s.SeedRatio,
            nameof(TorrentSettings.SeedTimeMinutes) => s.SeedTimeMinutes,
            nameof(TorrentSettings.PrivateSeedGoal) => s.PrivateSeedGoal,
            nameof(TorrentSettings.PrivateSeedRatio) => s.PrivateSeedRatio,
            nameof(TorrentSettings.SeedCompletionAction) => s.SeedCompletionAction,
            nameof(TorrentSettings.FreeSpaceReserveBytes) => s.FreeSpaceReserveBytes,
            nameof(TorrentSettings.TrackerIntervalSeconds) => s.TrackerIntervalSeconds,
            nameof(TorrentSettings.TrackerTimeoutSeconds) => s.TrackerTimeoutSeconds,
            nameof(TorrentSettings.PreviewPriority) => s.PreviewPriority,
            _ => null,
        };
}
