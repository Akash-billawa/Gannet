using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Core.Diagnostics;

public sealed class DiagnosticsHealthService : IDiagnosticsHealthService
{
    private readonly IAtomicJsonStore _store;
    private readonly string _dataRoot;

    public DiagnosticsHealthService(IAtomicJsonStore store, string dataRoot)
    {
        _store = store;
        _dataRoot = Path.GetFullPath(dataRoot);
    }

    public async Task<SystemDiagnosticReport> RunAsync(CancellationToken ct = default)
    {
        var checks = new List<DiagnosticCheckResult>();
        var stateDir = Path.Combine(_dataRoot, "state");

        try
        {
            PersistencePathGuard.Resolve(_dataRoot, stateDir);
            checks.Add(new DiagnosticCheckResult("Paths", HealthCheckSeverity.Healthy, "Storage locations are safe."));
        }
        catch (System.Security.SecurityException)
        {
            checks.Add(new DiagnosticCheckResult("Paths", HealthCheckSeverity.Critical,
                "A storage location is outside the allowed folder."));
        }

        foreach (var file in new[] { "settings.json", "downloads.json" })
        {
            var status = await _store.LoadRawAsync(file, ct).ConfigureAwait(false);
            checks.Add(new DiagnosticCheckResult(file,
                status.Status == StoreLoadStatus.Valid ? HealthCheckSeverity.Healthy : HealthCheckSeverity.Warning,
                status.Status == StoreLoadStatus.Valid
                    ? "Your " + file.Replace(".json", "") + " are safe."
                    : "Your " + file.Replace(".json", "") + " need repair."));
        }

        var drive = new DriveInfo(Path.GetPathRoot(_dataRoot)!);
        checks.Add(new DiagnosticCheckResult("FreeSpace",
            drive.AvailableFreeSpace < ResourceLimitsPolicy.Default.MinFreeDiskFloorBytes
                ? HealthCheckSeverity.Warning : HealthCheckSeverity.Healthy,
            drive.AvailableFreeSpace < ResourceLimitsPolicy.Default.MinFreeDiskFloorBytes
                ? "Free space is running low."
                : "Free space is healthy."));

        checks.Add(new DiagnosticCheckResult("Upgrade",
            File.Exists(Path.Combine(stateDir, "upgrade-in-progress.json"))
                ? HealthCheckSeverity.Warning : HealthCheckSeverity.Healthy,
            File.Exists(Path.Combine(stateDir, "upgrade-in-progress.json"))
                ? "An interrupted update can be restored."
                : "No interrupted update found."));

        var worst = checks.Any(c => c.Severity == HealthCheckSeverity.Critical) ? HealthCheckSeverity.Critical
            : checks.Any(c => c.Severity == HealthCheckSeverity.Warning) ? HealthCheckSeverity.Warning
            : HealthCheckSeverity.Healthy;
        return new SystemDiagnosticReport(worst, checks, DateTimeOffset.UtcNow);
    }
}
