using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.VpnGuard;

// TASK 0.89 (F23, §2.3 / AD-89-04): three-valued adapter state. Unknown is a
// Gannet derivation from enumeration failure and FAILS SAFE as Unbound — never
// rendered as bound, healthy or "all clear" (R-89-24/62).
public enum AdapterState
{
    Bound = 0,
    Unbound = 1,
    Unknown = 2
}

// AD-89-02/05: global binding options use a FULL engine restart (>1 s); there
// is no 200 ms socket-close capability on aria2 1.37.0.
public enum VpnAction
{
    PauseAll = 0,
    ResumeAll = 1,
    EngineRestart = 2
}

public sealed record VpnGuardConfig(
    int Version = 1,
    bool MasterEnabled = true,
    string? BoundAdapterGuid = null,
    bool AutoPauseOnLoss = true,
    bool AutoResumeOnRestore = true,
    bool DisableIpv6 = false,
    int ListenPort = 6881)
{
    public static VpnGuardConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!string.IsNullOrWhiteSpace(BoundAdapterGuid)
            && !Guid.TryParse(BoundAdapterGuid, out _)) errors.Add("invalid_adapter_guid");
        if (ListenPort < 1 || ListenPort > 65535) errors.Add("port_out_of_range");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// Injected adapter observation from the Windows OS measurement (host supplies
// it from NetworkAdapterInspector; the Core owns no adapter API).
public sealed record AdapterObservation(
    string AdapterId,
    bool IsUp,
    bool EnumerationSucceeded,
    bool GuidMatches);

// Pure evaluation result. CanDetermine=false => Unknown => fail-safe Unbound.
public sealed record VpnEvaluation(
    string AdapterId,
    AdapterState State,
    bool CanDetermine,
    string Reason,
    bool MayAct,
    DateTimeOffset AsOfUtc);

// Gate-attributed action result. PIDs are supplied by the shipped host.
public sealed record VpnActionResult(
    VpnAction Action,
    bool Applied,
    string GateReason,
    bool RestartRequired,
    int OldProcessId,
    int NewProcessId,
    string Disclosure,
    DateTimeOffset AsOfUtc);

public static class VpnFacts
{
    // Short, always-visible badge shown at the top of the panel; the full
    // HonestLimitsDisclosure remains available below the controls.
    public const string ShortDisclosure =
        "No 200 ms killswitch: engine restart (>1 s); HTTP binding applies to new clients only.";

    public const string HonestLimitsDisclosure =
        "Adapter state is a Windows OS measurement and is labelled as such. Unknown state fails safe as " +
        "Unbound: no auto-resume, no new starts, never presented as bound. --interface, disable-ipv6 and " +
        "listen-port are GLOBAL engine-startup options; changing one requires a Gate-routed FULL engine " +
        "restart (new PID, >1 s), which pauses all torrents — not instant. The 200 ms killswitch is NOT " +
        "achievable in v1: aria2 1.37.0 exposes no socket-close RPC and Gannet does not wrap forcePauseAll; " +
        "closure is process-level via the engine restart. No per-torrent interface binding and no real-time " +
        "traffic or IP-leak monitoring — aria2 has no RPC exposing a per-connection interface.";

    public static readonly string[] JournalKinds =
    {
        "vpn.adapter_state_changed", "vpn.adapter_lost", "vpn.adapter_restored",
        "vpn.torrents_paused", "vpn.torrents_resumed", "vpn.restart_pending",
        "vpn.config_changed", "vpn.flag_changed", "vpn.recovered", "vpn.invalid_store"
    };
}

// Compile-time statement: F23 adds no background polling and no forbidden key.
public static class VpnNarrowKeys
{
    public static readonly string[] Consumed = Array.Empty<string>();
    public static bool IsForbidden(string key)
        => key is not null && (key.Equals("bitfield", StringComparison.OrdinalIgnoreCase)
            || key.Equals("getPeers", StringComparison.OrdinalIgnoreCase)
            || key.Equals("files", StringComparison.OrdinalIgnoreCase)
            || key.Equals("adapterPoll", StringComparison.OrdinalIgnoreCase));
}
