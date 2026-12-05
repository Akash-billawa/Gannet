namespace Gannet.Core.Diagnostics;

public interface IDiagnosticsHealthService
{
    Task<SystemDiagnosticReport> RunAsync(CancellationToken ct = default);
}
