using System.Collections.Generic;
using ReaDM.Core.VpnGuard;

namespace ReaDM.Shell.ViewModels;

// TASK 0.89 (F23): PANEL-VPN view model. Adapter state, fail-safe disclosure,
// history and honest-limits text (200 ms killswitch CANNOT, engine restart >1 s).
public sealed class VpnPanelViewModel
{
    public string BoundStatus { get; set; } = "cannot determine";
    public IReadOnlyList<VpnHistoryRow> History { get; set; } = new List<VpnHistoryRow>();
    public string HonestLimits => VpnFacts.HonestLimitsDisclosure;
}

public sealed record VpnHistoryRow(string When, string Adapter, string State, string Action);
