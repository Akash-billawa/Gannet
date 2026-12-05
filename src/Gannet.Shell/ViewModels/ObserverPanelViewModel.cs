using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Casebook;
using Gannet.Core.Journal;
using Gannet.Core.Observer;

namespace Gannet.Shell.ViewModels;

// TASK 0.72 Phase E: read-only per-torrent observer view model. Shows a state
// badge, last transition, hold reason, sample age, and error card. No mutating
// controls - the Observer never acts on the engine.
public sealed class ObserverRowViewModel
{
    public string TorrentId { get; set; } = string.Empty;
    public string Gid { get; set; } = string.Empty;
    public string Badge { get; set; } = "Unknown";
    public string HoldReason { get; set; } = string.Empty;
    public string LastTransition { get; set; } = string.Empty;
    public string SampleAge { get; set; } = "as of --";
    public string ErrorCard { get; set; } = string.Empty;
}

public sealed class ObserverPanelViewModel
{
    public ObservableCollection<ObserverRowViewModel> Rows { get; } = new();

    public void Refresh(IReadOnlyList<JournalEvent> events)
    {
        Rows.Clear();
        foreach (var group in events.Where(e => e.torrent_id is not null).GroupBy(e => e.torrent_id!))
        {
            var list = group.OrderBy(e => e.ts_utc).ToList();
            var last = list.LastOrDefault();
            var stateEv = list.LastOrDefault(e => e.kind == "observer.state.changed");
            var errEv = list.LastOrDefault(e => e.kind == "error");
            string badge = "Unknown", hold = "", card = "";
            if (stateEv is not null)
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(stateEv.evidence_json);
                    if (doc.RootElement.TryGetProperty("to", out var to)) badge = to.GetString() ?? badge;
                    if (doc.RootElement.TryGetProperty("reason", out var r)) hold = r.GetString() ?? hold;
                    if (doc.RootElement.TryGetProperty("sample_age", out var sa)) { /* stored in evidence */ }
                }
                catch { }
            }
            int? code = null;
            if (errEv is not null)
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(errEv.evidence_json);
                    if (doc.RootElement.TryGetProperty("code", out var c) && c.TryGetInt32(out var cv)) code = cv;
                }
                catch { }
            }
            if (code is not null)
            {
                var entry = Aria2ErrorCodeCasebook.Lookup(code.Value);
                var diag = DoctorCardFactory.Build(code.Value);
                card = $"{entry.doctor_cause} ({entry.confidence}) - {entry.hold_reason}";
                if (diag.Count > 0) card += " | " + diag[0].Evidence;
            }
            Rows.Add(new ObserverRowViewModel
            {
                TorrentId = group.Key,
                Gid = last?.gid ?? string.Empty,
                Badge = badge,
                HoldReason = hold,
                LastTransition = stateEv?.kind ?? "none",
                SampleAge = "as of " + FormatSampleTime(last?.ts_utc),
                ErrorCard = card
            });
        }
    }

    private static string FormatSampleTime(string? ts)
    {
        if (string.IsNullOrEmpty(ts)) return "--";
        return DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "Z"
            : ts;
    }
}
