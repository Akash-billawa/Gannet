namespace Gannet.Core.Install;

public interface IUpgradeTransactionManager
{
    Task<UpgradeBackupManifest> BeginUpgradeBackupAsync(string fromVersion, string toVersion,
        CancellationToken ct = default);
    Task<UpgradeRollbackResult> DetectAndRecoverInterruptedUpgradeAsync(CancellationToken ct = default);
    Task<UpgradeRollbackResult> CompleteUpgradeAsync(InstallHealthReport health, CancellationToken ct = default);
    Task<UpgradeRollbackResult> RollbackFromBackupAsync(CancellationToken ct = default);
}
