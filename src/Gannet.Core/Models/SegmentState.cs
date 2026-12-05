namespace Gannet.Core.Models;

public enum SegmentStatus
{
    Pending,
    Running,
    Completed
}

public sealed class SegmentState
{
    public int Index { get; set; }
    public long Start { get; set; }
    public long End { get; set; }
    public long Downloaded { get; set; }
    public SegmentStatus Status { get; set; }
    public int Owner { get; set; }

    public long Remaining => End - Start + 1 - Downloaded;
    public bool IsComplete => Remaining <= 0;
}
