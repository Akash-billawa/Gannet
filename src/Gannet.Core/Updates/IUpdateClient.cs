namespace Gannet.Core.Updates;

public interface IUpdateClient
{
    Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
        bool isManualCheck = false, CancellationToken ct = default);
    bool ShouldRunScheduledCheck(DateTimeOffset nowUtc);
    Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null, CancellationToken ct = default);
    Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, CancellationToken ct = default);
}
