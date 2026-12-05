using Gannet.Core.Engine;

namespace Gannet.Core.Queues;

/// <summary>Adapter from WP-4.1 queue items to the WP-2.1/2.2 hardened router.</summary>
public sealed class HybridRouterQueueExecutor : IQueueDownloadExecutor
{
    private readonly IHybridDownloadRouter _router;
    private readonly Func<Guid, DownloadTransferRequest> _requestFactory;

    public HybridRouterQueueExecutor(IHybridDownloadRouter router, Func<Guid, DownloadTransferRequest> requestFactory)
    {
        _router = router;
        _requestFactory = requestFactory;
    }

    public Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default)
        => _router.ExecuteAsync(_requestFactory(downloadId), null, ct);
}
