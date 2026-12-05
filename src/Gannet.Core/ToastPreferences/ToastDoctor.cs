using System.Collections.Generic;

namespace Gannet.Core.ToastPreferences;

public sealed record ToastDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.97 (F27, §8 / R-97-37): Doctor cases with test / confidence / autonomy.
public static class ToastDoctor
{
    public static readonly IReadOnlyList<ToastDoctorCase> Cases = new[]
    {
        new ToastDoctorCase("delivery_failed",
            "In-app ShowToast did not complete", "visual result", "AskFirst",
            "No new framework is invoked; the existing in-app toast surface is left unchanged."),
        new ToastDoctorCase("post_close_risk",
            "A completion arrives during shutdown", "app lifecycle state", "AdviseOnly",
            "No post-close delivery (OQ7): no toast is queued or delivered after Gannet exits."),
        new ToastDoctorCase("toast_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Toast features inert; existing behavior applies by design."),
        new ToastDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; toast features inert.")
    };
}
