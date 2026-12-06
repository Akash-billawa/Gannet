namespace Gannet.Core.Updates;

public interface IUpdateClient
{
    Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
        bool isManualCheck = false, CancellationToken ct = default);
    bool ShouldRunScheduledCheck(DateTimeOffset nowUtc);
    Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null, CancellationToken ct = default);
    Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, CancellationToken ct = default);

    UpdatePolicyState Policy => UpdatePolicyState.Default;
    Task SetAutoCheckEnabledAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;

    async Task<UpdateDownloadResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
        string stagingRoot, bool requirePublisherSignature, IProgress<UpdateProgress>? progress,
        CancellationToken ct = default, bool resume = true)
    {
        var legacy = await DownloadAndStageUpdateAsync(manifest, installerUri, stagingRoot, ct).ConfigureAwait(false);
        return new UpdateDownloadResult(
            legacy.IsSuccess,
            legacy.StagedPath,
            legacy.ErrorCode,
            legacy.Reason,
            Verification: null,
            FinalUrl: installerUri.ToString(),
            Resumed: false,
            Restarted: false);
    }

    Task<UpdateVerificationResult> VerifyStagedInstallerAsync(UpdateManifest manifest, string stagedPath,
        string stagingRoot, bool requirePublisherSignature, CancellationToken ct = default)
        => Task.FromResult(new UpdateVerificationResult(false, false, false, PublisherSignatureStatus.Error, "Not available."));
}
