using Gannet.Core.Queues;

namespace Gannet.Shell;

/// <summary>
/// Canonical display names and stable internal keys for the built-in shell queues.
/// Internal shell keys ("General", "Synchronization queue") remain unchanged for
/// settings and downloads persistence compatibility while user-visible surfaces
/// show "Main Queue" and "Synchronization queue".
/// </summary>
internal static class QueueNames
{
    public const string MainQueueKey = "General";
    public const string MainQueueName = WellKnownQueueIds.MainQueueName; // "Main Queue"
    public const string SyncQueueKey = "Synchronization queue";
    public const string SyncQueueName = "Synchronization queue";

    public static string NormalizeKey(string? queue)
    {
        if (string.IsNullOrWhiteSpace(queue)) return MainQueueKey;
        var trimmed = queue.Trim();
        if (IsMainAlias(trimmed)) return MainQueueKey;
        if (IsSyncAlias(trimmed)) return SyncQueueKey;
        return trimmed;
    }

    public static string DisplayName(string? queue)
    {
        if (string.IsNullOrWhiteSpace(queue)) return MainQueueName;
        var trimmed = queue.Trim();
        if (IsMainAlias(trimmed)) return MainQueueName;
        if (IsSyncAlias(trimmed)) return SyncQueueName;
        return trimmed;
    }

    public static bool IsMainQueue(string? queue)
        => string.Equals(NormalizeKey(queue), MainQueueKey, StringComparison.Ordinal);

    public static bool IsSyncQueue(string? queue)
        => string.Equals(NormalizeKey(queue), SyncQueueKey, StringComparison.Ordinal);

    private static bool IsMainAlias(string trimmed)
        => string.Equals(trimmed, MainQueueKey, StringComparison.OrdinalIgnoreCase)
           || string.Equals(trimmed, MainQueueName, StringComparison.OrdinalIgnoreCase)
           || string.Equals(trimmed, "Main", StringComparison.OrdinalIgnoreCase)
           || string.Equals(trimmed, "Main download queue", StringComparison.OrdinalIgnoreCase);

    private static bool IsSyncAlias(string trimmed)
        => string.Equals(trimmed, SyncQueueKey, StringComparison.OrdinalIgnoreCase)
           || string.Equals(trimmed, "Sync", StringComparison.OrdinalIgnoreCase)
           || string.Equals(trimmed, "Sync Queue", StringComparison.OrdinalIgnoreCase);
}
