using System;
using System.Collections.Generic;
using Gannet.Core.Engine;
using Gannet.Core.VpnGuard;

namespace Gannet.Shell.ViewModels;

// TASK 0.89 (F23): PANEL-VPN view model. Adapter state, fail-safe disclosure,
// history and honest-limits text (200 ms killswitch CANNOT, engine restart >1 s).
public sealed class VpnPanelViewModel
{
    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; set; } = Array.Empty<NetworkAdapterInfo>();
    public string? SelectedAdapterId { get; set; }
    public string BoundStatus { get; set; } = "cannot determine";
    public IReadOnlyList<VpnHistoryRow> History { get; set; } = new List<VpnHistoryRow>();
    public string HonestLimits =>
        VpnFacts.HonestLimitsDisclosure +
        " Gannet HTTP socket binding applies to NEW clients only (existing in-flight clients are not retrofitted).";
}

public sealed record VpnHistoryRow(string When, string Adapter, string State, string Action);
