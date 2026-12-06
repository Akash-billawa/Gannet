using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Schedules;

// TASK 0.82 (F19, §5.9): view-model for PANEL-SCHED. Pure C# (no WPF dependency)
// so it is unit-pinnable in the Core assembly; the Shell binds to it.
public sealed class ScheduleWindowRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public bool ActiveNow { get; set; }
    public bool BindingAny { get; set; }
    public string WhyLine { get; set; } = "";
    public string ConflictBadge { get; set; } = "";
    public string DstBadge { get; set; } = "";
}

public sealed class SchedulePanelViewModel
{
    public List<ScheduleWindowRow> Rows { get; } = new();
    public string NextBoundaryText { get; set; } = "No active windows";
    public string EffectiveSummary { get; set; } = "";
    public string HelpText { get; set; } =
        "Schedule caps apply to the torrent engine only, at full value. " +
        "Downloads running in the HTTP engine slot are not affected. " +
        "Schedules run only while Gannet is running. When Gannet closes, the managed " +
        "engine stops, so no scheduled transitions occur.";

    public void Load(ScheduleDocument doc, WindowContribution contribution, DateTimeOffset now, TimeZoneInfo tz,
        DateTimeOffset? nextBoundary, IReadOnlyList<string> dstSkippedIds, ScheduleWindowEngine? engine = null)
    {
        Rows.Clear();
        var activeSet = new HashSet<string>(contribution.ActiveWindowIds, StringComparer.Ordinal);
        var bindings = new HashSet<string>(new[] { contribution.BindingDownloadId, contribution.BindingUploadId, contribution.BindingConcurrentId }
            .Where(s => !string.IsNullOrEmpty(s)), StringComparer.Ordinal);

        foreach (var w in doc.Windows)
        {
            var row = new ScheduleWindowRow
            {
                Id = w.Id, Name = w.Name, Enabled = w.Enabled,
                ActiveNow = doc.MasterEnabled && activeSet.Contains(w.Id),
                BindingAny = bindings.Contains(w.Id),
                ConflictBadge = activeSet.Count > 1 && activeSet.Contains(w.Id) ? "overlap" : "",
                DstBadge = dstSkippedIds.Contains(w.Id) ? "DST gap" : "",
            };
            var parts = new List<string>();
            if (w.DownloadLimit > 0) parts.Add($"down {w.DownloadLimit} B/s{(contribution.BindingDownloadId == w.Id ? " (binding)" : "")}");
            if (w.UploadLimit > 0) parts.Add($"up {w.UploadLimit} B/s{(contribution.BindingUploadId == w.Id ? " (binding)" : "")}");
            if (w.MaxConcurrent > 0) parts.Add($"slots {w.MaxConcurrent}{(contribution.BindingConcurrentId == w.Id ? " (binding)" : "")}");
            row.WhyLine = parts.Count == 0 ? "no contribution" : string.Join(", ", parts);
            Rows.Add(row);
        }

        NextBoundaryText = nextBoundary is null
            ? "No active windows"
            : "Next boundary " + TimeZoneInfo.ConvertTime(nextBoundary.Value, tz).ToString("yyyy-MM-dd HH:mm");
        EffectiveSummary = contribution.Any
            ? $"down {contribution.DownloadLimit} / up {contribution.UploadLimit} / slots {contribution.MaxConcurrent} (resolver-composed)"
            : "no schedule contribution";
    }

    public string LinterClassFor(ScheduleValidation v) => v.LinterClass;
}
