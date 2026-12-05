namespace Gannet.Core.Persistence;

public interface ISchemaMigration
{
    int FromVersion { get; }
    int ToVersion { get; }
    string Description { get; }
    Task ApplyAsync(MigrationContext context, CancellationToken ct);
}

public interface ISchemaMigrator
{
    int CurrentVersion { get; }
    Task<MigrationResult> MigrateToLatestAsync(CancellationToken ct = default);
}
