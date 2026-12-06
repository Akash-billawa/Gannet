namespace Gannet.Core.Security;

/// <summary>
/// WP-1.3: immutable, single-source-of-truth resource ceilings (REQ-SEC-015, THR-009).
/// User-supplied values are always clamped into the safe blueprint envelope.
/// </summary>
public sealed record ResourceLimitsPolicy
{
    public int MaxGlobalConcurrentDownloads { get; init; } = 10;
    public int MaxSegmentsPerDownload { get; init; } = 16;
    public int MaxQueuedIpcMessages { get; init; } = 50;
    public int MaxIpcFrameBytes { get; init; } = 262_144;          // 256 KiB
    public int MaxHttpResponseHeadersBytes { get; init; } = 65_536; // 64 KiB
    public int MaxManifestBytes { get; init; } = 16_777_216;        // 16 MiB
    public int MaxRedirectHops { get; init; } = 10;
    public int MaxLogTotalBytes { get; init; } = 52_428_800;        // 50 MiB
    public int MaxGrabberDepth { get; init; } = 5;
    public int MaxGrabberFiles { get; init; } = 1_000;
    public int MaxGrabberRequestsPerSecond { get; init; } = 4;
    public long MinFreeDiskFloorBytes { get; init; } = 209_715_200; // 200 MiB

    public static ResourceLimitsPolicy Default { get; } = new();

    /// <summary>Returns a policy whose every field is clamped to [1, blueprint ceiling].</summary>
    public static ResourceLimitsPolicy Clamp(ResourceLimitsPolicy? requested)
    {
        if (requested is null) return Default;
        var d = Default;
        return new ResourceLimitsPolicy
        {
            MaxGlobalConcurrentDownloads = ClampInt(requested.MaxGlobalConcurrentDownloads, 1, d.MaxGlobalConcurrentDownloads),
            MaxSegmentsPerDownload = ClampInt(requested.MaxSegmentsPerDownload, 1, d.MaxSegmentsPerDownload),
            MaxQueuedIpcMessages = ClampInt(requested.MaxQueuedIpcMessages, 1, d.MaxQueuedIpcMessages),
            MaxIpcFrameBytes = ClampInt(requested.MaxIpcFrameBytes, 1024, d.MaxIpcFrameBytes),
            MaxHttpResponseHeadersBytes = ClampInt(requested.MaxHttpResponseHeadersBytes, 1024, d.MaxHttpResponseHeadersBytes),
            MaxManifestBytes = ClampInt(requested.MaxManifestBytes, 1024, d.MaxManifestBytes),
            MaxRedirectHops = ClampInt(requested.MaxRedirectHops, 0, d.MaxRedirectHops),
            MaxLogTotalBytes = ClampInt(requested.MaxLogTotalBytes, 1024, d.MaxLogTotalBytes),
            MaxGrabberDepth = ClampInt(requested.MaxGrabberDepth, 0, d.MaxGrabberDepth),
            MaxGrabberFiles = ClampInt(requested.MaxGrabberFiles, 1, d.MaxGrabberFiles),
            MaxGrabberRequestsPerSecond = ClampInt(requested.MaxGrabberRequestsPerSecond, 1, d.MaxGrabberRequestsPerSecond),
            MinFreeDiskFloorBytes = Math.Clamp(requested.MinFreeDiskFloorBytes, 1024, d.MinFreeDiskFloorBytes)
        };
    }

    private static int ClampInt(int value, int min, int max) => Math.Clamp(value, min, max);
}
