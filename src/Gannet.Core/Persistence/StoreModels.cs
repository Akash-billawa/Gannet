using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Persistence;

public enum StoreLoadStatus { Missing, Valid, LegacyV0, Corrupt }

/// <summary>v1 canonical checksummed envelope used by every managed JSON store.</summary>
public sealed record VersionedEnvelope<T>
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; init; }
    [JsonPropertyName("storeName")] public string StoreName { get; init; } = "";
    [JsonPropertyName("writtenUtc")] public string WrittenUtc { get; init; } = "";
    [JsonPropertyName("payloadSha256")] public string PayloadSha256 { get; init; } = "";
    [JsonPropertyName("payload")] public T Payload { get; init; } = default!;
}

public sealed record SchemaMeta
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; init; }
    [JsonPropertyName("lastMigrationUtc")] public string? LastMigrationUtc { get; init; }
    [JsonPropertyName("cleanShutdown")] public bool CleanShutdown { get; init; }
}

public sealed record CheckpointRecord
{
    [JsonPropertyName("seq")] public long Seq { get; init; }
    [JsonPropertyName("ts")] public string Timestamp { get; init; } = "";
    [JsonPropertyName("dl")] public string DownloadId { get; init; } = "";
    [JsonPropertyName("seg")] public int SegmentIndex { get; init; }
    [JsonPropertyName("off")] public long Offset { get; init; }
    [JsonPropertyName("etag")] public string? EntityTag { get; init; }
    [JsonPropertyName("sha")] public string? ContentHash { get; init; }
    [JsonPropertyName("rst")] public bool Reset { get; init; }
}

public sealed record CheckpointEntry(
    Guid DownloadId, int SegmentIndex, long Offset, long Seq,
    string? EntityTag = null, string? ContentHash = null);

public sealed record JournalReplayResult
{
    public IReadOnlyDictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry> Entries { get; init; } =
        new Dictionary<(Guid, int), CheckpointEntry>();
    public int DiscardedTrailingLines { get; init; }
    public int DiscardedInteriorLines { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public sealed record StoreLoadResult<T>
{
    public StoreLoadStatus Status { get; init; }
    public int SchemaVersion { get; init; }
    public T? Value { get; init; }
    public JsonElement RawJson { get; init; }
    public string? Reason { get; init; }

    public static StoreLoadResult<T> Missing() => new() { Status = StoreLoadStatus.Missing };
    public static StoreLoadResult<T> Valid(int version, T value) => new() { Status = StoreLoadStatus.Valid, SchemaVersion = version, Value = value };
    public static StoreLoadResult<T> LegacyV0(JsonElement raw) => new() { Status = StoreLoadStatus.LegacyV0, SchemaVersion = 0, RawJson = raw };
    public static StoreLoadResult<T> Corrupt(string reason) => new() { Status = StoreLoadStatus.Corrupt, Reason = reason };
}

public sealed record MigrationContext(
    string StateDirectory,
    string BackupsDirectory,
    IAtomicJsonStore Store);

public sealed record MigrationResult
{
    public bool Success { get; init; }
    public int FromVersion { get; init; }
    public int ToVersion { get; init; }
    public string? Error { get; init; }
    public bool RolledBack { get; init; }
    public static MigrationResult Ok(int from, int to) => new() { Success = true, FromVersion = from, ToVersion = to };
    public static MigrationResult Failed(string error, bool rolledBack) => new() { Success = false, Error = error, RolledBack = rolledBack };
}

public enum RecoveryAction { RestoredFromBackup, RestoredFromMigrationBackup, RegeneratedDefaults, InitializedEmptyStore, Quarantined }

public sealed record CorruptStoreRecord(string StoreName, string QuarantinePath, string Reason, RecoveryAction Action);
public sealed record RecoveryNotice(string Message, bool IsWarning);

public sealed record RecoveryReport
{
    public bool WasUncleanShutdown { get; init; }
    public int InterruptedDownloadsPausedCount { get; init; }
    public int ReplayedCheckpointsCount { get; init; }
    public int DiscardedTornJournalLinesCount { get; init; }
    public IReadOnlyList<CorruptStoreRecord> CorruptStoresRecovered { get; init; } = Array.Empty<CorruptStoreRecord>();
    public IReadOnlyList<RecoveryNotice> Notices { get; init; } = Array.Empty<RecoveryNotice>();
    public static RecoveryReport Empty() => new();
}

/// <summary>
/// Carries the startup recovery report for later UI binding (Phase 3).
/// Implemented in Core so Shell can bind without a UI dependency in Core.
/// </summary>
public interface IRecoveryReportProvider
{
    RecoveryReport? Report { get; }
    void Set(RecoveryReport report);
}

public sealed class RecoveryReportProvider : IRecoveryReportProvider
{
    public RecoveryReport? Report { get; private set; }
    public void Set(RecoveryReport report) => Report = report;
}

// Typed failures required by the WP-1.1 failure matrix.
public sealed class PersistenceDiskFullException : IOException
{
    public PersistenceDiskFullException(string message, Exception inner) : base(message, inner) { }
}

public sealed class UnsupportedNewerSchemaException : Exception
{
    public int FoundVersion { get; }
    public int CurrentVersion { get; }
    public UnsupportedNewerSchemaException(int found, int current)
        : base($"Store schema version {found} is newer than supported version {current}.") { FoundVersion = found; CurrentVersion = current; }
}
