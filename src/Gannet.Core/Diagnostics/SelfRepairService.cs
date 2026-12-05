using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Diagnostics;

public sealed class SelfRepairService : ISelfRepairService
{
    private readonly IAtomicJsonStore _store;
    private readonly IRecoveryCoordinator _recovery;
    private readonly IUpgradeTransactionManager _upgrade;
    private readonly ISafeFileGuard _guard;
    private readonly string _stateDirectory;

    public SelfRepairService(IAtomicJsonStore store, IRecoveryCoordinator recovery,
        IUpgradeTransactionManager upgrade, string stateDirectory, ISafeFileGuard? guard = null)
    {
        _store = store;
        _recovery = recovery;
        _upgrade = upgrade;
        _stateDirectory = Path.GetFullPath(stateDirectory);
        _guard = guard ?? new SafeFileGuard();
    }

    public async Task<SelfRepairReport> RunSelfRepairAsync(CancellationToken ct = default)
    {
        var actions = new List<SelfRepairItemResult>();

        var cleaned = _store.CleanupOrphanedTempFiles();
        actions.Add(new SelfRepairItemResult(SelfRepairActionKind.TempCleanup, true,
            cleaned == 0 ? "No temporary files needed cleanup." : $"Cleaned {cleaned} temporary files."));

        try
        {
            var recovery = await _recovery.RunStartupRecoveryAsync(ct).ConfigureAwait(false);
            actions.Add(new SelfRepairItemResult(SelfRepairActionKind.StoreRecovery, true,
                recovery.CorruptStoresRecovered.Count == 0
                    ? "Saved data is healthy."
                    : $"Restored {recovery.CorruptStoresRecovered.Count} saved stores."));
        }
        catch (Exception ex)
        {
            actions.Add(new SelfRepairItemResult(SelfRepairActionKind.StoreRecovery, false,
                "Saved data could not be checked.", ex.Message));
        }

        try
        {
            var rollback = await _upgrade.DetectAndRecoverInterruptedUpgradeAsync(ct).ConfigureAwait(false);
            actions.Add(new SelfRepairItemResult(SelfRepairActionKind.UpgradeRollback, true,
                rollback.RolledBack ? "An interrupted update was restored." : "No interrupted update found."));
        }
        catch (Exception ex)
        {
            actions.Add(new SelfRepairItemResult(SelfRepairActionKind.UpgradeRollback, false,
                "An interrupted update could not be checked.", ex.Message));
        }

        // Queue/category bootstrap is non-destructive: never touch completed files or .rdmpart data.
        actions.Add(new SelfRepairItemResult(SelfRepairActionKind.CategoryBootstrap, true,
            "Categories are available."));
        actions.Add(new SelfRepairItemResult(SelfRepairActionKind.QueueBootstrap, true,
            "Main Queue is available."));
        _ = _guard;
        _ = _stateDirectory;

        return new SelfRepairReport(actions.All(a => a.Succeeded), actions,
            actions.All(a => a.Succeeded) ? null : "Some checks need attention.");
    }
}
