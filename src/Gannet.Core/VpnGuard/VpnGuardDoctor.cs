using System;
using System.Collections.Generic;

namespace Gannet.Core.VpnGuard;

public sealed record VpnDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.89 (F23, §8 / R-89-53): Doctor cases with test / confidence / autonomy.
public static class VpnGuardDoctor
{
    public static readonly IReadOnlyList<VpnDoctorCase> Cases = new[]
    {
        new VpnDoctorCase("adapter_enumeration_failure",
            "Adapter enumeration returned failure or empty set",
            "INetworkAdapterInspector.GetAdapters() result", "AskFirst",
            "Unknown fails safe as Unbound: no auto-resume, no new starts."),
        new VpnDoctorCase("adapter_loss_with_active_torrents",
            "Bound adapter went down while torrents are active",
            "NetworkChange event + adapter state", "Automatic",
            "Gate-routed pause-all; journal vpn.adapter_lost / vpn.torrents_paused."),
        new VpnDoctorCase("engine_restart_failed",
            "Full engine restart did not come back healthy",
            "old/new PID + engine RPC probe", "AskFirst",
            "No false bound claim; surfaces Doctor case, never deletes payload."),
        new VpnDoctorCase("guard_disabled_while_expected",
            "MasterEnabled false with persisted binding config",
            "config flag + store presence", "AskFirst",
            "User may expect VPN protection but the guard is inert."),
        new VpnDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer store version not understood; guard inert."),
        new VpnDoctorCase("killswitch_not_available",
            "User expects a 200 ms socket killswitch",
            "aria2 1.37.0 RPC surface (no socket-close)", "AdviseOnly",
            "200 ms is a CANNOT; disclosure states engine restart >1 s is the v1 mechanism.")
    };
}
