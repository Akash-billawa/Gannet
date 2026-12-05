using System;
using System.Collections.Generic;

namespace Gannet.Core.Scanner;

public sealed record ScannerDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.90 (F24, §8 / R-90-51): Doctor cases with test / confidence / autonomy.
public static class ScannerDoctor
{
    public static readonly IReadOnlyList<ScannerDoctorCase> Cases = new[]
    {
        new ScannerDoctorCase("scan_timeout",
            "Scan exceeds ScanTimeoutMs", "injected clock + process timeout", "AdviseOnly",
            "Unknown result — file stays held, never rendered clean."),
        new ScannerDoctorCase("scan_process_failure",
            "Scanner process fails to start or exits unexpectedly", "exit code + stderr", "AdviseOnly",
            "Error result — hold retained, no quarantine."),
        new ScannerDoctorCase("quarantine_directory_inaccessible",
            "Configured quarantine directory cannot be created/written", "filesystem probe", "AskFirst",
            "MOVE fails with error; file is never deleted."),
        new ScannerDoctorCase("restore_failed",
            "Restore MOVE fails (destination occupied)", "file-presence readback", "AskFirst",
            "Original and quarantine paths preserved; no deletion."),
        new ScannerDoctorCase("scanner_disabled_while_expected",
            "MasterEnabled false with persisted config", "config flag + store presence", "AskFirst",
            "User may expect scanning but the feature is inert."),
        new ScannerDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; scanner inert.")
    };
}
