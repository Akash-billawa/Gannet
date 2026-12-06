namespace Gannet.Core.Persistence;

public interface ICheckpointJournal : IAsyncDisposable
{
    /// <summary>
    /// MUST ONLY be called AFTER the segment bytes are written/flushed to the
    /// staging file. Enforces the 512 KiB / 2 s post-write checkpoint cadence.
    /// </summary>
    ValueTask RecordPostWriteAsync(
        Guid downloadId,
        int segmentIndex,
        long confirmedByteOffset,
        string? entityTag = null,
        string? contentHash = null,
        bool forceFlush = false,
        CancellationToken ct = default);

    ValueTask RecordSegmentResetAsync(Guid downloadId, int segmentIndex, CancellationToken ct = default);
    ValueTask FlushPendingAsync(CancellationToken ct = default);
    Task<JournalReplayResult> ReplayAsync(CancellationToken ct = default);
    Task CompactAsync(Func<IReadOnlyDictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry>, Task> commitSnapshotAsync, CancellationToken ct = default);
}
