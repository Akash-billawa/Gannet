using System.Collections.Generic;
using System.Linq;
// TriBool / Kleene are REUSED from Gannet.Core.Rules (see ResourceSnapshot.cs) — never redefined here.

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §2.1): configuration + frozen vocabularies for the resource
// watchdog. Mirrors the 0.83 F18 model style (RuleModel.cs). TriBool is referenced
// from Gannet.Core.Rules — this feature does not define a second three-valued logic.

public enum SignalHealth
{
    Available = 0,
    Unknown = 1,
    Stale = 2
}

public enum WatchdogStatus
{
    Healthy = 0,
    Degraded = 1,
    NotProtecting = 2,
    Idle = 3
}

// Exactly the three §2.7 levels. No fourth "warning" level exists.
public enum BrakeLevel
{
    Normal = 0,
    Brake = 1,
    Emergency = 2
}

// §2.1. Every field is persisted by WatchdogStore (R-84-01). Invalid values are
// never clamped: the store/evaluator go inert and a Doctor case is raised (R-84-07).
public sealed record WatchdogConfig(
    int Version = 1,
    bool MasterEnabled = true,
    int ConnectionBudget = 400,
    double EngageFactor = 1.00,
    double ReleaseFactor = 0.85,
    double EmergencyFactor = 1.50,
    int EngageDwellMs = 10000,
    int ReleaseDwellMs = 60000,
    int EmergencyDwellMs = 5000,
    int BrakeMaxConcurrent = 2,
    int EmergencyMaxConcurrent = 1,
    long MemoryBudgetBytes = 0,              // 0 = memory ladder disabled (D-84-01)
    long MemoryBrakeDownloadBytes = 0,       // 0 = no speed contribution
    long MemoryEmergencyDownloadBytes = 0,
    int StaleHoldMs = 60000,
    int ContributionExpiryMs = 15000,
    long DiskReserveBytes = 5L * 1024 * 1024 * 1024) // advisory floor; 0 disables
{
    public static WatchdogConfig Default => new();
    public static readonly WatchdogConfig Defaults = new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (ConnectionBudget < 1) errors.Add("budget<1");
        // §2.1: STRICT ordering Release < Engage < Emergency. Never clamp.
        if (!(ReleaseFactor > 0 && ReleaseFactor < EngageFactor
              && EngageFactor < EmergencyFactor))
            errors.Add("factor_order_not_strict");
        if (EngageDwellMs < 0) errors.Add("engage_dwell<0");
        if (ReleaseDwellMs < 0) errors.Add("release_dwell<0");
        if (EmergencyDwellMs < 0) errors.Add("emergency_dwell<0");
        if (StaleHoldMs < 0) errors.Add("stale_hold<0");
        if (ContributionExpiryMs < 0) errors.Add("expiry<0");
        if (BrakeMaxConcurrent < 1) errors.Add("brake_j<1");
        if (EmergencyMaxConcurrent < 1) errors.Add("emergency_j<1");
        if (MemoryBudgetBytes < 0) errors.Add("memory_budget<0");
        if (MemoryBrakeDownloadBytes < 0) errors.Add("memory_brake_bytes<0");
        if (MemoryEmergencyDownloadBytes < 0) errors.Add("memory_emergency_bytes<0");
        if (DiskReserveBytes < 0) errors.Add("disk_reserve<0");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;

    // D-84-02: coverage scope travels WITH the status. With MemoryBudgetBytes == 0
    // the memory ladder is not enabled, so an Unknown working set cannot make the
    // watchdog dishonest about the connection ladder's coverage.
    public IReadOnlyList<string> EnabledLadders =>
        MemoryBudgetBytes > 0 ? new[] { "connection", "memory" } : new[] { "connection" };
}

// D-84-02: the status report's coverage scope — which ladders are enabled, which
// signals they require, and which of those are not Available.
public sealed record CoverageScope(
    IReadOnlyList<string> EnabledLadders,
    IReadOnlyList<string> RequiredSignals,
    IReadOnlyList<string> UnknownSignals)
{
    public bool Covers(string ladder) => EnabledLadders.Any(x => string.Equals(x, ladder, StringComparison.OrdinalIgnoreCase));
    public bool Requires(string signal) => RequiredSignals.Any(x => string.Equals(x, signal, StringComparison.OrdinalIgnoreCase));
}

// D-84-05: documented end-to-end latency bound. No promises beyond this envelope.
// Components: poll <= 5s (Observer cadence, B6) + engage dwell 10s +
// C1 debounce 5s + driver <= 1s + apply (~0, subsumed by driver) => ~21s.
public static class WatchdogTiming
{
    public const int ObserverPollMaxMs = 5000;
    public const int EngageDwellMaxMs = 10000;
    public const int C1DebounceMaxMs = 5000;
    public const int DriverMaxMs = 1000;
    public const int ApplyMaxMs = 0;
    public const int EndToEndLatencyBoundMs =
        ObserverPollMaxMs + EngageDwellMaxMs + C1DebounceMaxMs + DriverMaxMs + ApplyMaxMs; // 21000

    public const string EndToEndLatencyBoundDescription =
        "poll<=5s + engage dwell 10s + C1 debounce 5s + driver<=1s + apply(~0) => ~21s end-to-end bound";
}

// §2.6: the nominal per-torrent sum is NOT a hard ceiling; the leecher branch
// adds up to five connections per round with no bt-max-peers check (B4).
public static class WatchdogBudgetFacts
{
    public const int DefaultBtMaxPeers = 55; // aria2 1.37.0 documented default, default-derived
    public const int LeecherGrowthPerRound = 5;
    public const string OvershootDisclosure =
        "Reactive only: nominal bt-max-peers sum is not a ceiling; the leecher branch may add connections without a cap check, and rounds repeat (unbounded overshoot).";
}
