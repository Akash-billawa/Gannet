using ReaDM.Core.Scanner;

namespace ReaDM.Shell.ViewModels;

// TASK 0.90 (F24): PANEL-SCANNER view model. Scan/quarantine status and the
// verbatim honest-limits disclosure (MOVE-only, opt-in, Gate budget, no
// real-time hook).
public sealed class ScannerPanelViewModel
{
    public string ScanStatus { get; set; } = "no scan";
    public string QuarantineStatus { get; set; } = "none";
    public string HonestLimits => ScannerFacts.HonestLimitsDisclosure;
}
