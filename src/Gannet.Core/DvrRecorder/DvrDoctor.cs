using System.Collections.Generic;

namespace Gannet.Core.DvrRecorder;

public sealed record DvrDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.93 (F15, §8 / R-93-32): Doctor cases with test / confidence / autonomy.
public static class DvrDoctor
{
    public static readonly IReadOnlyList<DvrDoctorCase> Cases = new[]
    {
        new DvrDoctorCase("snapshot_exhausted",
            "Finite HLS playlist segment list exhausted", "segment-list count", "AdviseOnly",
            "One-shot capture ends with dvr.snapshot_exhausted — NOT an ENDLIST/stream-end signal."),
        new DvrDoctorCase("remux_failed",
            "Existing HLS assembly/remux failed", "pipeline result", "AskFirst",
            "No new muxer is invoked; failure reported, no partial-file claim."),
        new DvrDoctorCase("live_dash_unsupported",
            "User supplied a dynamic (live) DASH MPD", "DashManifest.cs:61-64 parser refusal", "AdviseOnly",
            "Captured as CANNOT; no new parser path, no bypass."),
        new DvrDoctorCase("recorder_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Recorder inert; existing behavior applies by design."),
        new DvrDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; recorder inert.")
    };
}
