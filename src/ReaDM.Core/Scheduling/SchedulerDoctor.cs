using System.Collections.Generic;

namespace ReaDM.Core.Scheduling;

// TASK 0.82 (F19, §8): Doctor cases for the scheduler. Each names its test,
// confidence basis and autonomy default; never auto-fixes payload (G1).
public sealed record SchedulerDoctorCase(string Test, string ConfidenceBasis, string AutonomyDefault);

public static class SchedulerDoctor
{
    public static IReadOnlyList<SchedulerDoctorCase> Cases() => new[]
    {
        new SchedulerDoctorCase("Schedule store JSON parses and validates",
            "deterministic parse + schema validation", "AdviseOnly"),
        new SchedulerDoctorCase("Window can fire at least once in its DST-local year",
            "TimeZoneInfo invalid-time analysis", "AdviseOnly"),
        new SchedulerDoctorCase("Master enabled while at least one window is valid",
            "store state cross-check", "AskFirst"),
        new SchedulerDoctorCase("UseCapResolver=true for scheduler contribution",
            "feature-flag read", "AskFirst"),
        new SchedulerDoctorCase("Time zone / clock unchanged since last evaluation",
            "tz id + monotonic clock compare", "AdviseOnly"),
        new SchedulerDoctorCase("Store version <= supported version",
            "version field compare", "AskFirst"),
    };
}
