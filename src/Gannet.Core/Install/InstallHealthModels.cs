namespace Gannet.Core.Install;

public sealed record UpgradeBackupFileEntry(string RelativePath, string Sha256, long Length);

public sealed record UpgradeBackupManifest(
    string FromVersion,
    string ToVersion,
    string BackupDirectoryName,
    DateTimeOffset CreatedUtc,
    IReadOnlyList<UpgradeBackupFileEntry> Files);

public sealed record UpgradeMarkerState(
    string FromVersion,
    string ToVersion,
    string BackupDirectoryName,
    DateTimeOffset StartedUtc);

public sealed record HealthCheckItem(string Name, bool Passed, string? Detail);

public sealed record InstallHealthReport(
    bool Healthy,
    IReadOnlyList<HealthCheckItem> Items,
    string? Reason);

public sealed record UpgradeRollbackResult(
    bool RolledBack,
    int RestoredFileCount,
    string? Notice);
