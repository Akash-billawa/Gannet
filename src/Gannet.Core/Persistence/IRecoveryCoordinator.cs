namespace Gannet.Core.Persistence;

public interface IRecoveryCoordinator
{
    Task<RecoveryReport> RunStartupRecoveryAsync(CancellationToken ct = default);
    Task MarkCleanShutdownAsync(CancellationToken ct = default);
}
