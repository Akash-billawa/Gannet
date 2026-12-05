using Gannet.Core.Engine;

namespace Gannet.Core.Persistence;

/// <summary>
/// WP-1.1 configuration for the durable JSON store layer. All values are
/// injectable so tests can use an isolated data root and a fake clock.
/// </summary>
public sealed record PersistenceOptions
{
    public string DataRootPath { get; init; } = ProfileRoot.Root;

    public string StateDirectory => Path.Combine(DataRootPath, "state");
    public string BackupsDirectory => Path.Combine(DataRootPath, "backups");
    public string CorruptDirectory => Path.Combine(DataRootPath, "corrupt");

    public const int CheckpointByteInterval = 524_288; // 512 KiB
    public static readonly TimeSpan CheckpointTimeInterval = TimeSpan.FromSeconds(2);
    public const int JournalCompactionMaxBytes = 4_194_304; // 4 MiB
    public const int JournalCompactionMaxEntries = 2_000;
    public const int MaxMigrationBackups = 5;

    public int ByteInterval { get; init; } = CheckpointByteInterval;
    public TimeSpan TimeInterval { get; init; } = CheckpointTimeInterval;
    public int JournalMaxBytes { get; init; } = JournalCompactionMaxBytes;
    public int JournalMaxEntries { get; init; } = JournalCompactionMaxEntries;
    public int MaxBackups { get; init; } = MaxMigrationBackups;
}
