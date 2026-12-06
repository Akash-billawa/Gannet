using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Shell.ViewModels;

// TASK 0.85 (F4 / Swarm Balance Controller): PANEL-PEERS view model.
// Coverage-scoped status (no Healthy on an Unknown required signal), level +
// C1 binding contribution, narrow-key signal table with availability/age,
// swarm balance metrics, and the honest-limits text (AD-85-01 re-scope).
public sealed class BalancePanelViewModel
{
    private string _status = "Idle";
    private string _coverage = "seed + upload balance + active count";
    private string _level = "Normal";
    private IReadOnlyList<BalanceSignalRow> _signals = Array.Empty<BalanceSignalRow>();
    private IReadOnlyList<MetricRow> _metrics = Array.Empty<MetricRow>();

    public string Status => _status;
    public string StatusBadge => $"{_status} ({_coverage})";
    public string Level => _level;
    public IReadOnlyList<BalanceSignalRow> Signals => _signals;
    public IReadOnlyList<MetricRow> Metrics => _metrics;
    public string Advisory { get; private set; } = "";

    public string HonestLimits =>
        "Gannet-side inference only; no individual peer control. aria2 exposes no RPC to ban, disconnect, " +
        "or force-choke a specific peer, and no peer RTT. Signals are the Observer's narrow keys only " +
        "(numSeeders, connections, uploadSpeed, downloadSpeed, active count) — no getPeers, no bitfield, " +
        "no new polling. Seed ratio and balance are Gannet derivations, not swarm truth. Unknown signals " +
        "mean reduced or no monitoring, never Healthy. Torrent engine slot only.";

    public void Update(string status, string coverage, string level,
        IEnumerable<BalanceSignalRow> signals, IEnumerable<MetricRow> metrics, string advisory = "")
    {
        _status = status; _coverage = coverage; _level = level;
        _signals = signals.ToList(); _metrics = metrics.ToList(); Advisory = advisory;
    }
}

public sealed record BalanceSignalRow(string Name, string Health, string AsOfAge, string Value = "");
public sealed record MetricRow(string Name, string Value, string Quality);
