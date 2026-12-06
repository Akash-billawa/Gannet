using System.Diagnostics;
using Gannet.Core.Queues;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Soak;

public sealed record LeakSnapshot(
    long HeapBytes,
    int HandleCount,
    long WorkingSetBytes,
    int SessionHeaders,
    int ActiveSlots,
    DateTimeOffset At);

/// <summary>Periodic resource snapshots with bounded-growth assertions for soak runs.</summary>
public static class LeakAssertions
{
    public static LeakSnapshot Capture(IEphemeralSessionHeaderStore? headers = null,
        GlobalConcurrencyGovernor? governor = null)
    {
        var process = Process.GetCurrentProcess();
        return new LeakSnapshot(
            GC.GetTotalMemory(false),
            process.HandleCount,
            process.WorkingSet64,
            headers?.ActiveEntryCount ?? 0,
            governor?.ActiveCount ?? 0,
            DateTimeOffset.UtcNow);
    }

    public static void AssertStable(IReadOnlyList<LeakSnapshot> snapshots,
        long maxHeapGrowthBytes = 96L * 1024 * 1024, int maxHandleGrowth = 96)
    {
        if (snapshots.Count < 2) return;
        var first = snapshots[0];
        var last = snapshots[^1];
        Assert.True(last.SessionHeaders == 0, $"leaked session headers: {last.SessionHeaders}");
        Assert.True(last.ActiveSlots == 0, $"leaked concurrency slots: {last.ActiveSlots}");
        Assert.True(last.HandleCount - first.HandleCount <= maxHandleGrowth,
            $"handle growth {last.HandleCount - first.HandleCount} > {maxHandleGrowth}");
        Assert.True(last.HeapBytes - first.HeapBytes <= maxHeapGrowthBytes,
            $"heap growth {last.HeapBytes - first.HeapBytes} > {maxHeapGrowthBytes}");
        // No monotonic handle growth across the whole sample sequence.
        var increases = 0;
        for (var i = 1; i < snapshots.Count; i++)
            if (snapshots[i].HandleCount > snapshots[i - 1].HandleCount) increases++;
        Assert.True(increases < snapshots.Count / 2 + 1, "handle count grew monotonically");
    }
}
