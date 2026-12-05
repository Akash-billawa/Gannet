namespace Gannet.Core.Engine;

/// <summary>
/// WP-2.1 pluggable secondary backend contract (REQ-ARCH-001). Existing working
/// adapters (aria2c, torrent, HLS/DASH, FTP) are hosted behind this interface
/// without modifying or deleting their implementations.
/// </summary>
public interface IDownloadBackendAdapter
{
    string Name { get; }
    bool CanHandle(Uri sourceUri);
    Task<DownloadExecutionResult> ExecuteAsync(
        DownloadTransferRequest request,
        IProgress<DownloadProgressEvent>? progress = null,
        CancellationToken ct = default);
}
