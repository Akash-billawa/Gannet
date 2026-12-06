using System.Collections.Generic;

namespace Gannet.Core.SoakHarness;

public sealed record SoakDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.98 (F28, §8): Doctor cases with test / confidence / autonomy.
public static class SoakDoctor
{
    public static readonly IReadOnlyList<SoakDoctorCase> Cases = new[]
    {
        new SoakDoctorCase("soak_terminated_unexpectedly",
            "Soak ended before duration or workload bound", "harness telemetry", "AskFirst",
            "No unbounded retry; matrix rows already produced are retained, partial rows marked PARTIAL."),
        new SoakDoctorCase("production_profile_write_risk",
            "Any write detected outside disposable profile", "path observation", "AskFirst",
            "Soak halts; the write is reported, never silently accepted."),
        new SoakDoctorCase("soak_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Soak features inert; existing behavior applies by design."),
        new SoakDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; soak features inert.")
    };
}
