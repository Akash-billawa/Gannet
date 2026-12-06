using Gannet.Core.Engine;

namespace Gannet.Core.Queues;

public interface IQueueDownloadExecutor
{
    Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default);
}
