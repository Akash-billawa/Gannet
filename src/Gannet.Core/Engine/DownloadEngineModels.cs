namespace Gannet.Core.Engine;

/// <summary>WP-2.1 canonical download lifecycle states.</summary>
public enum DownloadLifecycleState
{
    Queued,
    Running,
    Paused,
    Completed,
    Canceled,
    Failed
}

public enum HashAlgorithmKind { Sha256, Sha512, Md5 }

public readonly record struct SegmentRange(long StartOffset, long EndOffset);

public sealed record SegmentSnapshot(int SegmentIndex, long StartOffset, long EndOffset, long ConfirmedOffset)
{
    public long RemainingBytes => EndOffset >= ConfirmedOffset ? EndOffset - ConfirmedOffset + 1 : 0;
}

public sealed record IntegrityExpectation(HashAlgorithmKind Algorithm, string ExpectedHex);

public sealed record PreFlightDiskCheckResult(
    bool Fat32FileSizeLimitExceeded,
    bool InsufficientDiskSpace,
    long MissingBytes,
    string? DriveFormat,
    string? Reason);

public sealed record DownloadTransferRequest(
    Guid DownloadId,
    Uri SourceUri,
    string DestinationDirectory,
    string FileName,
    long? ExpectedTotalBytes,
    IntegrityExpectation? Integrity = null,
    bool AllowFtp = false);

public sealed record DownloadExecutionResult(
    DownloadLifecycleState State,
    string? FinalFilePath,
    long BytesTransferred,
    string? ErrorCode = null,
    string? Reason = null,
    string? PauseReason = null);

public sealed record DownloadProgressEvent(
    Guid DownloadId,
    long ConfirmedBytes,
    long? TotalBytes,
    int ActiveSegments,
    DownloadLifecycleState State);
