using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Queue;

namespace Gannet.Shell.ViewModels;

public sealed class QueueRowViewModel
{
    public string ReaadmId { get; set; } = string.Empty;
    public int? Position { get; set; }
    public string State { get; set; } = string.Empty;
    public string Lane { get; set; } = "normal";
    public string Pin { get; set; } = string.Empty;
    public string Score { get; set; } = "0";
    public string DoctorBadge { get; set; } = string.Empty;
    public string Speed { get; set; } = "0 B/s";
    public string Eta { get; set; } = "—";
    public string ScoreComponents { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
}

// TASK 0.77 (R7): queue view model. Slot math comes exclusively from
// QueueSlotCalculator; no caller re-implements the seeder filter.
public sealed class QueueViewModel
{
    private readonly QueueService _service;
    public ObservableCollection<QueueRowViewModel> Rows { get; } = new();
    public string SlotBar { get; private set; } = "active_downloads=0/3 · active_seeds=0";
    public string Status { get; private set; } = "Ready.";

    public QueueViewModel(QueueService service) { _service = service; Refresh(); }

    public void Refresh()
    {
        Rows.Clear();
        foreach (var r in _service.Ordered())
        {
            var score = ScoreModel.Score(r);
            Rows.Add(new QueueRowViewModel
            {
                ReaadmId = r.reaadm_id.Length > 18 ? r.reaadm_id[..18] + "…" : r.reaadm_id,
                Position = r.position, State = r.is_stopped ? "on resume" : "queued",
                Lane = r.lane, Pin = r.pinned ? (r.pinned_reason == "locked" ? "🔒 locked" : "📌 pinned") : string.Empty,
                Score = score.ToString("0"), DoctorBadge = r.stall_penalty < 0 ? "stall" : string.Empty,
                ScoreComponents = $"priority={r.priority}, lane={r.lane}, stall={r.stall_penalty:0}, last_activity={(DateTimeOffset.UtcNow - r.last_activity).TotalSeconds:0}s",
                IsPinned = r.pinned
            });
        }
        var s = new QueueEngineSnapshot { MaxConcurrent = 3 };
        SlotBar = $"active_downloads={QueueSlotCalculator.ActiveDownloads(s).Count}/{s.MaxConcurrent} · active_seeds={QueueSlotCalculator.ActiveSeeds(s).Count}";
        Status = $"{Rows.Count} queued — {DateTime.Now:HH:mm:ss}";
    }

    public string Pin(string id, string reason = "user_drag")
    {
        _service.Pins.Pin(id, reason); Refresh();
        Status = $"Pinned {id} ({reason})."; return Status;
    }

    public string Unpin(string id)
    {
        _service.Pins.Unpin(id); Refresh();
        Status = $"Unpinned {id}."; return Status;
    }

    public string Reorder(string id, int pos)
    {
        var ok = _service.Pins.ReorderWhilePinned(id, pos);
        Refresh();
        Status = ok ? $"Reordered {id} to {pos} (pinned)." : "Reorder refused (locked).";
        return Status;
    }
}
