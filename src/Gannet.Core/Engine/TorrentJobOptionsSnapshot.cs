namespace Gannet.Core.Engine;

// TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): the TorrentJobOptionsSnapshot
// is the immutable "option map contract" of one torrent job. When a user submits a
// torrent, the effective New-torrents settings at THAT MOMENT are captured with the
// job so that later global edits never mutate what the running job was told to do
// (unless the user opts in via "Apply to running torrents", which re-stamps the
// snapshot and re-creates the job).
//
// The snapshot deliberately covers only the fields TorrentOptionBuilder emits into
// the aria2 option map (plus the ReverifyExistingData mode consumed by the call
// site). Probe/start-time semantics (after-metadata action, auto-start, metadata
// timeouts) are NOT job-relevant and are intentionally excluded: a re-created job
// does not re-probe or re-select automatically.
//
// The snapshot is serialized per-row by the store; older rows without a snapshot
// simply keep behaving as they always did (a fresh snapshot is stamped at the
// next submit).
public sealed class TorrentJobOptionsSnapshot
{
    public bool TorrentLinksAsPayload { get; set; }
    public bool KeepFetchedMetadata { get; set; }
    public TorrentVerificationMode ReverifyExistingData { get; set; }
    public TorrentFileAllocationMode FileAllocation { get; set; }
    public bool AutoFileAllocationByVolume { get; set; }
    public bool EnablePeerExchange { get; set; }
    public bool EnableLocalPeerDiscovery { get; set; }
    public string FallbackTrackers { get; set; } = string.Empty;
    public string ExcludedTrackers { get; set; } = string.Empty;
    public int TrackerConnectTimeoutSeconds { get; set; }
    public int TrackerTimeoutSeconds { get; set; }
    public int TrackerIntervalSeconds { get; set; }
    public TorrentEncryptionMode EncryptionMode { get; set; }
    public int StallTimeoutSeconds { get; set; }
    public TorrentSeedGoalMode SeedGoal { get; set; }
    public double SeedRatio { get; set; }
    public double SeedTimeMinutes { get; set; }
    public TorrentPreviewPriority PreviewPriority { get; set; }
    // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption jobs.
    public bool SeedExistingFiles { get; set; }

    public static TorrentJobOptionsSnapshot From(TorrentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new TorrentJobOptionsSnapshot
        {
            TorrentLinksAsPayload = settings.TorrentLinksAsPayload,
            KeepFetchedMetadata = settings.KeepFetchedMetadata,
            ReverifyExistingData = settings.ReverifyExistingData,
            FileAllocation = settings.FileAllocation,
            AutoFileAllocationByVolume = settings.AutoFileAllocationByVolume,
            EnablePeerExchange = settings.EnablePeerExchange,
            EnableLocalPeerDiscovery = settings.EnableLocalPeerDiscovery,
            FallbackTrackers = settings.FallbackTrackers,
            ExcludedTrackers = settings.ExcludedTrackers,
            TrackerConnectTimeoutSeconds = settings.TrackerConnectTimeoutSeconds,
            TrackerTimeoutSeconds = settings.TrackerTimeoutSeconds,
            TrackerIntervalSeconds = settings.TrackerIntervalSeconds,
            EncryptionMode = settings.EncryptionMode,
            StallTimeoutSeconds = settings.StallTimeoutSeconds,
            SeedGoal = settings.SeedGoal,
            SeedRatio = settings.SeedRatio,
            SeedTimeMinutes = settings.SeedTimeMinutes,
            PreviewPriority = settings.PreviewPriority,
        };
    }

    public void ApplyTo(TorrentSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.TorrentLinksAsPayload = TorrentLinksAsPayload;
        target.KeepFetchedMetadata = KeepFetchedMetadata;
        target.ReverifyExistingData = ReverifyExistingData;
        target.FileAllocation = FileAllocation;
        target.AutoFileAllocationByVolume = AutoFileAllocationByVolume;
        target.EnablePeerExchange = EnablePeerExchange;
        target.EnableLocalPeerDiscovery = EnableLocalPeerDiscovery;
        target.FallbackTrackers = FallbackTrackers;
        target.ExcludedTrackers = ExcludedTrackers;
        target.TrackerConnectTimeoutSeconds = TrackerConnectTimeoutSeconds;
        target.TrackerTimeoutSeconds = TrackerTimeoutSeconds;
        target.TrackerIntervalSeconds = TrackerIntervalSeconds;
        target.EncryptionMode = EncryptionMode;
        target.StallTimeoutSeconds = StallTimeoutSeconds;
        target.SeedGoal = SeedGoal;
        target.SeedRatio = SeedRatio;
        target.SeedTimeMinutes = SeedTimeMinutes;
        target.PreviewPriority = PreviewPriority;
    }
}
