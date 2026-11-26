using ReaDM.Core.Engine;

namespace ReaDM.Core.Queues;

public interface IQueueDownloadExecutor
{
    Task<DownloadExecutionResult> ExecuteAsync(Guid downloadId, CancellationToken ct = default);
}
