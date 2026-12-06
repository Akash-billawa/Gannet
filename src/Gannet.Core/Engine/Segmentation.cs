using Gannet.Core.Models;

namespace Gannet.Core.Engine;

public static class Segmentation
{
    public const long MinPieceSize = 1 << 20;

    public static List<SegmentState> PlanSegments(long totalSize, int connectionCount)
    {
        if (totalSize <= 0)
        {
            return [NewSegment(0, 0, totalSize - 1)];
        }

        var maxConnections = (int)Math.Max(1, Math.Min(connectionCount, totalSize / MinPieceSize == 0 ? 1 : totalSize / MinPieceSize));
        maxConnections = Math.Clamp(maxConnections, 1, Math.Max(1, connectionCount));

        var count = (int)Math.Clamp(totalSize / MinPieceSize, 1, maxConnections == 0 ? 1 : maxConnections);
        if (count < 1) count = 1;

        var baseSize = totalSize / count;
        var remainder = totalSize % count;

        var result = new List<SegmentState>(count);
        var position = 0L;
        for (var i = 0; i < count; i++)
        {
            var size = baseSize + (i < remainder ? 1 : 0);
            result.Add(NewSegment(i, position, position + size - 1));
            position += size;
        }

        return result;
    }

    public static bool TrySplit(SegmentState segment, int newIndex, long minSlice, int owner, out SegmentState? newSegment)
    {
        newSegment = null;
        if (segment.Status != SegmentStatus.Running) return false;
        var remaining = segment.Remaining;
        if (remaining < 2 * minSlice) return false;

        var currentPos = segment.Start + segment.Downloaded;
        var mid = currentPos + remaining / 2;
        if (mid - currentPos < minSlice || segment.End - mid < minSlice) return false;

        newSegment = new SegmentState
        {
            Index = newIndex,
            Start = mid + 1,
            End = segment.End,
            Downloaded = 0,
            Owner = owner
        };
        segment.End = mid;
        return true;
    }

    private static SegmentState NewSegment(int index, long start, long end)
    {
        return new SegmentState { Index = index, Start = start, End = end };
    }
}
