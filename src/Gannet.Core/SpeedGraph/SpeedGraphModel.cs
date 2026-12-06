using System;
using System.Collections.Generic;

namespace Gannet.Core.SpeedGraph;

// TASK 0.96 (F26) — ADDITIVE UI integration over the shipped
// DownloadRow.PropertyChanged("SpeedText") event. No shipped speed history or
// chart control existed; this adds a bounded ring buffer + minimal WPF shape
// rendering in the Shell. No polling, no charting engine (AD-96-02).
public sealed record SpeedGraphConfig(
    int Version = 1,
    bool MasterEnabled = true,
    bool ShowSpeedGraph = false,
    int HistoryWindowSeconds = 60)
{
    public static SpeedGraphConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (HistoryWindowSeconds <= 0) errors.Add("window<=0");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record SpeedSample(string RowId, double BytesPerSecond, DateTimeOffset AtUtc);

public sealed record SpeedDisplayRequest(
    string RequestId, bool Visible, string Source, DateTimeOffset AtUtc);

public sealed record SpeedSampleRecord(
    string EventId, string RowId, double BytesPerSecond, int BufferCount, DateTimeOffset AtUtc);

public static class SpeedFacts
{
    public const string StatusDisplayed = "displayed";
    public const string StatusRejected = "rejected";

    public const string HonestLimitsDisclosure =
        "No shipped speed history buffer or chart control existed in Gannet. This feature adds ONLY an " +
        "event-driven sampler on the existing DownloadRow.PropertyChanged(\"SpeedText\") event, a bounded " +
        "in-memory ring buffer (HistoryWindowSeconds), and minimal rendering with built-in WPF shapes " +
        "(Polyline/Canvas). It adds no new charting engine/library, no engine class, no timers, no polling " +
        "loop, no MainWindow.xaml structural rewrite, and no rebind of existing AutomationIds (AT-13). " +
        "The graph reflects only speed values the existing pipeline reports via SpeedText — never invented " +
        "samples. Display visibility is user-initiated; default behavior is unchanged, and the graph shows " +
        "only the configured bounded window of real samples.";

    public static readonly string[] JournalKinds =
    {
        "speedgraph.display_toggled", "speedgraph.sample_processed", "speedgraph.history_pruned",
        "speedgraph.config_changed", "speedgraph.flag_changed", "speedgraph.recovered", "speedgraph.invalid_store"
    };
}
