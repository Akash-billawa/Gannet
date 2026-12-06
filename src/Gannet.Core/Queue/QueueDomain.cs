using System;
using System.Collections.Generic;

namespace Gannet.Core.Queue;

// TASK 0.77 (R1): queue row / lane model. Queue state is the source of truth
// for position; every mutation routes through the Gate at the Shell boundary.
public enum QueueLane { normal = 0, high_priority = 1, low_priority = 2, seeding = 3, dead = 4 }

public sealed class QueueRow
{
    public string reaadm_id { get; set; } = string.Empty;
    public string lane { get; set; } = "normal";
    public int? position { get; set; }
    public bool pinned { get; set; }
    public string pinned_reason { get; set; } = string.Empty;
    public int priority { get; set; }
    public DateTimeOffset updated_at { get; set; }
    public string updated_by { get; set; } = "system";
    public bool is_stopped { get; set; }
    public int sequence { get; set; }
    public string? infohash_short { get; set; }
    public double stall_penalty { get; set; }
    public DateTimeOffset last_activity { get; set; }

    public QueueLane Lane
    {
        get => Enum.TryParse<QueueLane>(lane, out var l) ? l : QueueLane.normal;
        set => lane = value.ToString();
    }
}

// Read-only engine snapshot used by slot math / reconciliation.
public sealed record QueueEngineRow(string Gid, bool Seeder, string Status, int WaitingPosition);
public sealed class QueueEngineSnapshot
{
    public IReadOnlyList<QueueEngineRow> Rows { get; init; } = Array.Empty<QueueEngineRow>();
    public int MaxConcurrent { get; init; } = 3;
}
