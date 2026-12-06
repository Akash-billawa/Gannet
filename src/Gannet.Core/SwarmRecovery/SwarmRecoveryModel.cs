using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.SwarmRecovery;

// TASK 0.88 (F2, §2 / AD-88-04): F2-local privacy tri-state. The shipped row
// exposes a plain bool that cannot distinguish absent metadata from public;
// Unknown is a Gannet derivation from metadata availability and fails safe.
public enum TorrentPrivacy
{
    Public = 0,
    Private = 1,
    Unknown = 2
}

// AD-88-01: PEX/LSD are global ADD_ONLY options with no per-torrent slot, so
// they are advisory only — not a v1 recovery action.
public enum RecoveryAction
{
    SubstituteTrackers = 0,
    CircuitBreak = 1
}

// §2.1 configuration. Invalid config => inert + Doctor + journal, never a
// silent clamp (R-88-02/07/08).
public sealed record SwarmRecoveryConfig(
    int Version = 1,
    bool MasterEnabled = true,
    long StallSpeedThresholdBps = 1024,
    int StallDwellMs = 60000,
    int ProgressWindowMs = 120000,
    int MaxRecoveryAttempts = 2,
    int RecoveryCooldownMs = 600000,
    IReadOnlyList<string>? SubstituteTrackerList = null,
    bool EnablePexLsdAdvisory = true,
    bool EnableTrackerSubstitution = true)
{
    private static readonly IReadOnlyList<string> FallbackTrackers = new[]
    {
        "http://tracker.opentrackr.org:1337/announce",
        "udp://open.stealth.si:80/announce"
    };

    // Bundled default fallback trackers (curated public list, user-overridable).
    public static readonly IReadOnlyList<string> DefaultTrackers =
        ResolveDefaultTrackers(Gannet.Core.Engine.TorrentPublicTrackers.Trackers);

    public static IReadOnlyList<string> ResolveDefaultTrackers(IReadOnlyList<string>? curated)
        => curated is { Count: > 0 } ? curated : FallbackTrackers;

    public IReadOnlyList<string> Trackers => SubstituteTrackerList ?? DefaultTrackers;

    public static SwarmRecoveryConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (StallSpeedThresholdBps < 0) errors.Add("stall_speed_negative");
        if (StallDwellMs < 0) errors.Add("stall_dwell_negative");
        if (ProgressWindowMs < 0) errors.Add("progress_window_negative");
        if (MaxRecoveryAttempts < 1) errors.Add("max_attempts_lt_1");
        if (RecoveryCooldownMs < 0) errors.Add("recovery_cooldown_negative");
        foreach (var uri in Trackers)
            if (!IsValidTrackerUri(uri)) errors.Add("invalid_tracker_uri");
        return errors.Distinct().ToArray();
    }

    public bool IsValid => Validate().Count == 0;

    public static bool IsValidTrackerUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return false;
        return u.Scheme is "http" or "https" or "udp" or "wss";
    }
}

// One frozen narrow-key snapshot. Null = Unknown, never zero/healthy (§2.2).
public sealed record StallSnapshot(
    string TorrentId,
    string? Status,
    long? CompletedLength,
    long? DownloadSpeed,
    long? Connections,
    long? NumSeeders,
    bool IsComplete,
    bool EngineRunning,
    DateTimeOffset AsOfUtc);

// Injected per-torrent progress state — the evaluator owns no timer and reads
// no process state (R-88-12).
public sealed record RecoveryProgressState(
    long? LastCompletedLength,
    DateTimeOffset? LastProgressUtc,
    DateTimeOffset? FirstLowSpeedUtc,
    int RecoveryAttempts,
    DateTimeOffset? LastRecoveryUtc)
{
    public static RecoveryProgressState Empty => new(null, null, null, 0, null);
}

// Pure stall verdict. CanDetermine=false => "cannot determine", never "stalled".
public sealed record StallEvaluation(
    string TorrentId,
    bool CanDetermine,
    bool IsStalled,
    string Reason,
    IReadOnlyList<string> SubSignals,
    TorrentPrivacy Privacy,
    DateTimeOffset AsOfUtc);

// Gate-attributed recovery result. All figures are Gannet derivations over
// narrow keys, labelled; Prioritize-equivalent here is the tracker list.
public sealed record SwarmRecoveryResult(
    string TorrentId,
    RecoveryAction Action,
    bool Applied,
    string GateReason,
    IReadOnlyList<string> TrackerList,
    bool RestartRequired,
    string Disclosure,
    DateTimeOffset AsOfUtc);

// §8 honest limits and centrally registered journal kinds.
public static class SwarmFacts
{
    public const string HonestLimitsDisclosure =
        "Stall detection is a Gannet heuristic over Observer narrow keys, not tracker-failure truth. " +
        "Precise announce-failure detection needs the F16 log-tap (deferred, privacy-gated). " +
        "Tracker recovery appends Gannet fallback trackers to the torrent's embedded announce list; " +
        "it never removes embedded trackers. PEX/LSD are global add-time options and are advisory only — " +
        "F2 never toggles them per torrent. Recovery is restart-scoped and Gate-budgeted (300 s cool-down, " +
        "6/day); latency is bounded by the cool-down and restart time, never instant or reactive-per-second. " +
        "Private and Unknown-privacy torrents are never auto-recovered. A slow-but-healthy swarm can look " +
        "stalled; dwell and multiple signals mitigate false positives, which are disclosed.";

    public const string DhtAdvisory =
        "DHT routing-table inspection, bootstrap-node rotation and node counting are aria2 CANNOTs; " +
        "F2 only checks the global DHT-enabled flag and recommends enablement as an advisory.";

    public const string PexLsdAdvisory =
        "PEX/LSD are global add-time options and are advisory only; " +
        "F2 never toggles them per torrent.";
}

public static class SwarmJournalKinds
{
    public static readonly string[] All =
    {
        "swarm.stall_detected", "swarm.recovery_requested", "swarm.gate_blocked",
        "swarm.restart_pending", "swarm.trackers_substituted", "swarm.circuit_broken",
        "swarm.config_changed", "swarm.flag_changed", "swarm.recovered", "swarm.invalid_store"
    };

    public static bool IsSwarmKind(string kind) => Array.IndexOf(All, kind) >= 0;
}

// Compile-time statement: F2 consumes the same eight narrow keys as F12/F6
// and adds no background bitfield/getPeers RPC (R-88-15/55).
public static class SwarmNarrowKeys
{
    public static readonly string[] Consumed =
    {
        "status", "completedLength", "downloadSpeed", "connections", "numSeeders"
    };

    public static bool IsForbidden(string key)
        => key is not null && (key.Equals("bitfield", StringComparison.OrdinalIgnoreCase)
            || key.Equals("getPeers", StringComparison.OrdinalIgnoreCase)
            || key.Equals("files", StringComparison.OrdinalIgnoreCase)
            || key.Equals("trackerErrors", StringComparison.OrdinalIgnoreCase)
            || key.Equals("announceResult", StringComparison.OrdinalIgnoreCase));
}
