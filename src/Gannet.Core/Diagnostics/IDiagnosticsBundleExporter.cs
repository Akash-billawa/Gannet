namespace Gannet.Core.Diagnostics;

public interface IDiagnosticsBundleExporter
{
    Task<DiagnosticBundleResult> ExportAsync(string outputDirectory, SystemDiagnosticReport report,
        IReadOnlyList<DiagnosticLogEntry>? logEntries = null, CancellationToken ct = default);
}
