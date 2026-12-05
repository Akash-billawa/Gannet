using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Watchdog;

namespace Gannet.Shell.ViewModels;

// TASK 0.84 (F25): view-model for PANEL-WATCHDOG. Status badge (coverage-scoped,
// D-84-02), level + per-option binding contribution, per-signal availability/age
// table, over-subscription advisory, C1 click-through, honest-limits text.
public sealed class WatchdogPanelViewModel
{
    private WatchdogStatus _status = WatchdogStatus.Idle;
    private BrakeLevel _level = BrakeLevel.Normal;
    private IReadOnlyList<SignalRow> _signals = Array.Empty<SignalRow>();
    private string _coverage = "Connection only";

    public WatchdogStatus Status => _status;
    public BrakeLevel Level => _level;
    public IReadOnlyList<SignalRow> Signals => _signals;
    public string CoverageScope => _coverage;
    public bool OverSubscribed { get; private set; }
    public string Advisory { get; private set; } = "";

    // D-84-02: Healthy is scoped to enabled ladders; never read as full protection.
    public string StatusBadge => $"{_status} ({_coverage})";

    public string HonestLimits =>
        "Connection protection only; memory is not monitored on this build (no working-set provider). "
        + "Profile-volume disk-free space is reported as a signal and low reserve raises an advisory, but it does not brake or hold downloads yet. "
        + "The watchdog is reactive, not preventive (the leecher branch can add peers with no cap check). "
        + "Connection pressure lowers only the active-download cap (-j); speed caps are not throttled. "
        + "Worst case to engage Brake: ~21s (poll + dwell + C1 debounce + driver + apply). "
        + "Torrent engine slot only. The connection budget is a Gannet policy, not an aria2 setting.";

    public void Update(WatchdogStatus status, BrakeLevel level, string coverage,
        IEnumerable<SignalRow> signals, bool overSubscribed, string advisory)
    {
        _status = status; _level = level; _coverage = coverage;
        _signals = signals.ToList(); OverSubscribed = overSubscribed; Advisory = advisory;
    }
}

public sealed record SignalRow(string Name, string Health, string AsOfAge, string Value = "—");
