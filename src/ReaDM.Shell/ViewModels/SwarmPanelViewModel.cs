using System.Collections.Generic;
using ReaDM.Core.SwarmRecovery;

namespace ReaDM.Shell.ViewModels;

// TASK 0.88 (F2): PANEL-SWARM view model. Stall heuristic status, recovery
// status/history, private restriction and verbatim honest-limits disclosure.
public sealed class SwarmPanelViewModel
{
    public string StallIndicator { get; set; } = "cannot determine";
    public string RecoveryStatus { get; set; } = "no recovery";
    public IReadOnlyList<SwarmHistoryRow> History { get; set; } = new List<SwarmHistoryRow>();
    public string HonestLimits => SwarmFacts.HonestLimitsDisclosure + " " + SwarmFacts.DhtAdvisory;
}

public sealed record SwarmHistoryRow(string When, string Action, string Verdict, string Reason);
