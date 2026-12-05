namespace Gannet.Core.Schedules;

using Gannet.Core.Queues;

public interface ISystemPowerExecutor
{
    Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason, Guid requestId,
        CancellationToken ct = default);
}
