namespace Gannet.Core.Diagnostics;

public interface ISelfRepairService
{
    Task<SelfRepairReport> RunSelfRepairAsync(CancellationToken ct = default);
}
