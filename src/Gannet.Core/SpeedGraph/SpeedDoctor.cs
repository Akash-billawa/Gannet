using System.Collections.Generic;

namespace Gannet.Core.SpeedGraph;

public sealed record SpeedDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.96 (F26, §8 / R-96-37): Doctor cases with test / confidence / autonomy.
public static class SpeedDoctor
{
    public static readonly IReadOnlyList<SpeedDoctorCase> Cases = new[]
    {
        new SpeedDoctorCase("render_failed",
            "WPF shape rendering did not complete", "visual result", "AskFirst",
            "No new charting engine is invoked; existing WPF UI is left unchanged."),
        new SpeedDoctorCase("no_speed_events",
            "No PropertyChanged(SpeedText) events arrived", "event subscription", "AdviseOnly",
            "Graph stays empty — no fabricated samples; existing speed labels keep working."),
        new SpeedDoctorCase("graph_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Graph features inert; existing behavior applies by design."),
        new SpeedDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; graph features inert.")
    };
}
