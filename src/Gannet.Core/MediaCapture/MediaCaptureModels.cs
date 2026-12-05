namespace Gannet.Core.MediaCapture;

public enum MediaContainerKind { Mp4, WebM, Hls, Dash, AudioOnly }
public enum DrmSchemeKind { None, Widevine, PlayReady, FairPlay, ClearKey, SampleAes, UnknownDrm }

public sealed record MediaSegmentSpec(
    Uri Uri,
    long? ByteRangeStart,
    long? ByteRangeLength,
    TimeSpan? Duration,
    string? InitializationUri);

public sealed record MediaTrackSpec(
    string Id,
    bool IsVideo,
    int? Width,
    int? Height,
    int? Bitrate,
    string Codecs,
    string? Language,
    string? InitializationUri,
    IReadOnlyList<MediaSegmentSpec> Segments);

public sealed record MediaQualityOption(
    string Id,
    string Label,
    int? Height,
    int? Bitrate,
    string Container,
    Uri SourceUri,
    MediaTrackSpec? Video,
    MediaTrackSpec? Audio,
    bool IsAudioOnly = false);

public sealed record DrmDetectionResult(
    bool IsProtected,
    DrmSchemeKind Scheme,
    string? ErrorCode,
    string? UserMessage,
    bool RequiresAes128Key = false,
    Uri? KeyUri = null,
    bool IsInvalid = false);

public sealed record MediaInspectionResult(
    bool IsSuccess,
    MediaContainerKind ContainerKind,
    IReadOnlyList<MediaQualityOption> Qualities,
    bool IsLiveStream,
    bool DrmProtected,
    DrmSchemeKind DrmScheme,
    string? ErrorCode,
    string? UserMessage,
    long? ContentLength,
    string? SanitizedFileName)
{
    public static MediaInspectionResult DrmBlocked(DrmSchemeKind scheme, string? message = null)
        => new(false, MediaContainerKind.Hls, Array.Empty<MediaQualityOption>(), false, true, scheme,
            "ERR_DRM_PROTECTED", message ?? DrmDetectionPolicy.RefusalMessage(scheme), null, null);

    public static MediaInspectionResult Failed(string errorCode, string userMessage)
        => new(false, MediaContainerKind.Mp4, Array.Empty<MediaQualityOption>(), false, false,
            DrmSchemeKind.None, errorCode, userMessage, null, null);
}

public sealed record MediaDownloadRequest(
    Uri SourceUri,
    Guid DownloadId,
    string DestinationDirectory,
    string FileName,
    MediaQualityOption? SelectedQuality = null,
    bool PreferProgressive = true);

public sealed record MediaDownloadResult(
    bool IsSuccess,
    string? FinalFilePath,
    long BytesDownloaded,
    string? ErrorCode,
    string? UserMessage);

public sealed record MediaProgressEvent(Guid DownloadId, long BytesDownloaded, long? TotalBytes, string Stage);

public sealed record RemuxRequest(
    string VideoInputPath,
    string? AudioInputPath,
    string DestinationDirectory,
    string OutputFileName,
    string OutputFormat,
    bool FastStart,
    Uri? OriginUrl,
    TimeSpan Timeout);

public sealed record RemuxResult(bool IsSuccess, string? OutputPath, string? ErrorCode, string? Reason);

public sealed record FfmpegVerificationResult(
    bool IsVerified,
    string? CanonicalBinaryPath,
    string? ComputedSha256Hex,
    string? ErrorCode,
    string? Reason);

public sealed record HlsParseResult(
    bool IsSuccess,
    bool IsMaster,
    IReadOnlyList<MediaQualityOption> Qualities,
    IReadOnlyList<MediaTrackSpec> Tracks,
    bool IsLiveStream,
    string? ErrorCode,
    string? Reason);

public sealed record DashParseResult(
    bool IsSuccess,
    IReadOnlyList<MediaQualityOption> Qualities,
    bool IsLiveStream,
    string? ErrorCode,
    string? Reason);
