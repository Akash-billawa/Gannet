using System.Collections.Generic;

namespace Gannet.Core.ToolbarResponsive;

public sealed record ToolbarDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.95 (F17, §8 / R-95-37): Doctor cases with test / confidence / autonomy.
public static class ToolbarDoctor
{
    public static readonly IReadOnlyList<ToolbarDoctorCase> Cases = new[]
    {
        new ToolbarDoctorCase("adaptation_failed",
            "Existing ApplyToolbar adaptation did not complete", "WPF layout result", "AskFirst",
            "No new layout engine is invoked; existing toolbar layout is left unchanged."),
        new ToolbarDoctorCase("dpi_event_unavailable",
            "Window.DpiChanged not raised on this platform/build", "WPF event subscription", "AdviseOnly",
            "SizeChanged path (already shipped) continues to drive responsive density; no polling fallback."),
        new ToolbarDoctorCase("responsive_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Responsive features inert; existing behavior applies by design."),
        new ToolbarDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; responsive features inert.")
    };
}
