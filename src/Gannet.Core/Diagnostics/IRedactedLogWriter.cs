namespace Gannet.Core.Diagnostics;

public interface IRedactedLogWriter : IAsyncDisposable
{
    Task WriteAsync(DiagnosticLogLevel level, string message, string? source = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<DiagnosticLogEntry>> ReadRecentEntriesAsync(int maxLines = 200,
        CancellationToken ct = default);
}
