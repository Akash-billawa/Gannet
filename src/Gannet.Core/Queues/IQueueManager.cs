namespace Gannet.Core.Queues;

public interface IQueueManager : IAsyncDisposable
{
    event EventHandler<QueueStateChangedEventArgs>? QueueStateChanged;
    event EventHandler<QueueCompletedEventArgs>? QueueCompleted;

    Task InitializeAsync(CancellationToken ct = default);
    Task<DownloadQueueDefinition> CreateQueueAsync(string name, QueuePolicy? policy = null, CancellationToken ct = default);
    Task RenameQueueAsync(Guid queueId, string newName, CancellationToken ct = default);
    Task UpdatePolicyAsync(Guid queueId, QueuePolicy newPolicy, CancellationToken ct = default);
    Task DeleteQueueAsync(Guid queueId, CancellationToken ct = default);
    IReadOnlyList<DownloadQueueDefinition> GetQueues();
    DownloadQueueDefinition? GetQueue(Guid queueId);

    Task EnqueueAsync(Guid queueId, Guid downloadId, QueueItemPriority priority = QueueItemPriority.Normal, CancellationToken ct = default);
    Task RemoveItemAsync(Guid queueId, Guid downloadId, CancellationToken ct = default);
    Task MoveItemAsync(Guid queueId, Guid downloadId, int targetIndex, CancellationToken ct = default);
    Task MoveItemUpAsync(Guid queueId, Guid downloadId, CancellationToken ct = default);
    Task MoveItemDownAsync(Guid queueId, Guid downloadId, CancellationToken ct = default);
    Task MoveToTopAsync(Guid queueId, Guid downloadId, CancellationToken ct = default);
    Task MoveToBottomAsync(Guid queueId, Guid downloadId, CancellationToken ct = default);
    Task SetItemPriorityAsync(Guid queueId, Guid downloadId, QueueItemPriority priority, CancellationToken ct = default);

    Task StartQueueAsync(Guid queueId, CancellationToken ct = default);
    Task PauseQueueAsync(Guid queueId, CancellationToken ct = default);
    Task ResumeQueueAsync(Guid queueId, CancellationToken ct = default);
    Task StopQueueAsync(Guid queueId, CancellationToken ct = default);
    Task StopAllQueuesAsync(TimeSpan gracefulTimeout, CancellationToken ct = default);
}
