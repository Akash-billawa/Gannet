namespace ReaDM.Core.Schedules;

using ReaDM.Core.Queues;

public interface ISystemPowerExecutor
{
    Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason, Guid requestId,
        CancellationToken ct = default);
}
