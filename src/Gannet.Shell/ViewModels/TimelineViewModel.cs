using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Shell.ViewModels;

// TASK 0.72 Phase E: read-only Timeline backed by the Journal. Gaps are shown
// explicitly ("Gannet closed ..."), and a GID change does not break continuity
// because rows are keyed by torrent_id, not gid.
public sealed class TimelineRowViewModel
{
    public string Ts { get; set; } = string.Empty;
    public string TorrentId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public bool IsGap { get; set; }
}

public sealed class TimelineViewModel
{
    public ObservableCollection<TimelineRowViewModel> Rows { get; } = new();

    public void Refresh(IReadOnlyList<JournalEvent> events, TimeSpan? gapThreshold = null)
    {
        Rows.Clear();
        var gap = gapThreshold ?? TimeSpan.FromMinutes(2);
        JournalEvent? prev = null;
        foreach (var e in events.OrderBy(x => x.ts_utc))
        {
            if (prev is not null && DateTimeOffset.TryParse(prev.ts_utc, out var pt)
                && DateTimeOffset.TryParse(e.ts_utc, out var et) && et - pt > gap)
            {
                Rows.Add(new TimelineRowViewModel
                {
                    Ts = pt.ToString("HH:mm"),
                    Kind = "gap",
                    Detail = $"Gannet closed {pt:HH:mm}-{et:HH:mm}",
                    IsGap = true
                });
            }
            Rows.Add(new TimelineRowViewModel
            {
                Ts = DateTimeOffset.TryParse(e.ts_utc, out var t) ? t.ToString("HH:mm:ss") : e.ts_utc,
                TorrentId = e.torrent_id ?? string.Empty,
                Kind = e.kind,
                Detail = string.IsNullOrEmpty(e.gid) ? string.Empty : "gid=" + e.gid[..Math.Min(8, e.gid.Length)]
            });
            prev = e;
        }
    }
}
