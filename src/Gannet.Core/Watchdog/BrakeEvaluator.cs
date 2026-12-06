using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Rules; // TriBool / Kleene reused from F18.

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §2.7/§2.5): PURE deterministic evaluator.
//   (ResourceSnapshot, WatchdogConfig, WatchdogDwellState, now) -> WatchdogResult
// No I/O, no RPC, no uninjected clock reads. Dwell counters are injected state,
// passed in and returned. Mirrors the 0.83 F18 RuleEvaluator shape.

public sealed record WatchdogDwellState(
    BrakeLevel Level = BrakeLevel.Normal,       // effective level, used by stale hold
    BrakeLevel ConnectionLevel = BrakeLevel.Normal,
    BrakeLevel MemoryLevel = BrakeLevel.Normal,
    DateTimeOffset? ConnBrakeSince = null,
    DateTimeOffset? ConnEmergencySince = null,
    DateTimeOffset? ConnReleaseSince = null,
    DateTimeOffset? MemBrakeSince = null,
    DateTimeOffset? MemEmergencySince = null,
    DateTimeOffset? MemReleaseSince = null,
    DateTimeOffset? StaleSince = null,
    // E-84-09: carried so the evaluator can emit watchdog.signal_restored when a
    // previously-Unknown required signal becomes Available again. Null = none.
    string[]? LastUnknownSignals = null)
{
    public static WatchdogDwellState Initial => new();
}

public sealed record WatchdogResult(
    WatchdogStatus Status,
    CoverageScope CoverageScope,
    BrakeLevel Level,
    BrakeLevel ConnectionLevel,
    BrakeLevel MemoryLevel,
    bool ConnectionPressure,
    bool MemoryPressure,
    IReadOnlyDictionary<string, long> Contributions,
    string Reason,
    WatchdogDwellState NextState,
    bool OverSubscriptionAdvisory,
    IReadOnlyList<string> UnknownSignals,
    string? JournalEventKind,
    long ObservedConnections,
    long Budget,
    int SnapshotAgeMs,
    // AD-84-02 ¶4: a level change and a signal-health change are both real and
    // must both be journaled when they coincide; neither takes precedence.
    IReadOnlyList<string>? JournalEventKinds = null,
    // Disk reserve is an advisory signal: it is reported and journaled, but it
    // deliberately does not create a brake or a hold in F25.
    bool DiskPressure = false,
    long AvailableDiskBytes = 0)
{
    // Every consumer that cannot handle multiple kinds still sees the first.
    public IReadOnlyList<string> AllJournalKinds => JournalEventKinds
        ?? (JournalEventKind is null ? Array.Empty<string>() : new[] { JournalEventKind });

    public bool HasContribution(string option) => Contributions.ContainsKey(option);
    public static readonly IReadOnlyDictionary<string, long> NoContributions =
        new Dictionary<string, long>(StringComparer.Ordinal);
}

public static class BrakeEvaluator
{
    // §2.5 lever names — the three GLOBAL cap options owned by C1.
    public const string OptionConcurrent = "max-concurrent-downloads";
    public const string OptionDownload = "max-overall-download-limit";
    public const string OptionUpload = "max-overall-upload-limit";

    public static WatchdogResult Evaluate(
        ResourceSnapshot snapshot,
        WatchdogConfig config,
        WatchdogDwellState state,
        DateTimeOffset now)
    {
        var ageMs = (int)Math.Max(0, (now - snapshot.BuiltAtUtc).TotalMilliseconds);
        var budget = config.ConnectionBudget;

        // §2.1 / R-84-07 and R-84-23: invalid config/budget => inert, never clamp.
        var availableDisk = snapshot.AvailableDiskBytes.CanExertPressure ? snapshot.AvailableDiskBytes.Value : 0;
        var diskPressure = snapshot.AvailableDiskBytes.CanExertPressure
                           && config.DiskReserveBytes > 0
                           && snapshot.AvailableDiskBytes.Value < config.DiskReserveBytes;

        if (!config.IsValid || budget < 1)
            return Inert(snapshot, config, state, ageMs, "invalid_config",
                WatchdogStatus.NotProtecting, "watchdog.invalid_store");

        if (!config.MasterEnabled)
            return Inert(snapshot, config, state, ageMs, "master_off", WatchdogStatus.Idle, null);

        // §2.3: engine not running => Idle, Normal, no contribution.
        if (config.MasterEnabled && snapshot.EngineRunning == TriBool.False)
            return Inert(snapshot, config, state, ageMs, "engine_idle", WatchdogStatus.Idle, null);
        if (snapshot.EngineRunning == TriBool.Unknown)
            return Inert(snapshot, config, state, ageMs, "engine_unknown", WatchdogStatus.NotProtecting,
                "watchdog.signal_unknown");

        // D-84-02: coverage scope travels with status. The memory ladder is only
        // enabled when MemoryBudgetBytes > 0; an Unknown working set is irrelevant
        // to coverage when the ladder is disabled.
        var enabled = config.EnabledLadders;
        var required = new List<string> { "aggregateConnections" };
        if (config.MemoryBudgetBytes > 0) required.Add("workingSetBytes");

        var unknown = new List<string>();
        void Check(string name, SignalSample s)
        {
            if (required.Contains(name, StringComparer.OrdinalIgnoreCase) && !s.IsAvailable)
                unknown.Add($"{name}:{(s.IsStale ? "stale" : "unknown")}");
        }
        Check("aggregateConnections", snapshot.AggregateConnections);
        Check("workingSetBytes", snapshot.WorkingSetBytes);

        var scope = new CoverageScope(enabled, required, unknown);

        WatchdogStatus coverageStatus = unknown.Count == 0 ? WatchdogStatus.Healthy
            : unknown.Count >= required.Count ? WatchdogStatus.NotProtecting
            : WatchdogStatus.Degraded;

        var overSubscribed = snapshot.EffectivePeersSum.CanExertPressure
                             && snapshot.EffectivePeersSum.Value > budget;

        // §2.3: stale core => hold current level for StaleHoldMs, then release to
        // Normal with reason stale_release. Bounded and deterministic (R-84-14).
        if (snapshot.IsCoreStale(now))
        {
            var staleSince = state.StaleSince ?? now;
            var heldFor = now - staleSince;
            var nextStaleState = state with { StaleSince = staleSince };
            if (heldFor >= TimeSpan.FromMilliseconds(config.StaleHoldMs))
            {
                return new WatchdogResult(coverageStatus, scope, BrakeLevel.Normal,
                    BrakeLevel.Normal, BrakeLevel.Normal, false, false,
                    WatchdogResult.NoContributions, "stale_release",
                    nextStaleState with { Level = BrakeLevel.Normal, ConnectionLevel = BrakeLevel.Normal,
                        MemoryLevel = BrakeLevel.Normal, ConnBrakeSince = null, ConnEmergencySince = null,
                        ConnReleaseSince = null, MemBrakeSince = null, MemEmergencySince = null, MemReleaseSince = null },
                    overSubscribed, unknown,
                    state.Level != BrakeLevel.Normal ? "watchdog.stale_release" : null,
                    snapshot.ObservedConnections, budget, ageMs, null, diskPressure, availableDisk);
            }
            var heldLevel = state.Level;
            var heldLadder = state.ConnectionLevel != BrakeLevel.Normal ? state.ConnectionLevel : state.MemoryLevel;
            var heldContributions = heldLevel == BrakeLevel.Normal ? WatchdogResult.NoContributions
                : ContributionsFor(heldLevel, heldLadder, config, connectionPressure: state.ConnectionLevel != BrakeLevel.Normal);
            return new WatchdogResult(coverageStatus, scope, heldLevel,
                state.ConnectionLevel, state.MemoryLevel,
                state.ConnectionLevel != BrakeLevel.Normal, state.MemoryLevel != BrakeLevel.Normal,
                heldContributions, "stale_hold", nextStaleState,
                overSubscribed, unknown, null, snapshot.ObservedConnections, budget, ageMs, null, diskPressure, availableDisk);
        }

        // §2.4: connection ladder always on; memory ladder only when configured.
        var observed = snapshot.ObservedConnections;
        var conn = StepLadder(
            state.ConnectionLevel,
            snapshot.AggregateConnections.CanExertPressure,
            observed,
            config.EngageFactor * budget,
            config.EmergencyFactor * budget,
            config.ReleaseFactor * budget,
            config.EngageDwellMs, config.EmergencyDwellMs, config.ReleaseDwellMs,
            state.ConnBrakeSince, state.ConnEmergencySince, state.ConnReleaseSince, now);

        (BrakeLevel level, DateTimeOffset? brakeSince, DateTimeOffset? emergencySince, DateTimeOffset? releaseSince) mem =
            (BrakeLevel.Normal, null, null, null);
        if (config.MemoryBudgetBytes > 0)
        {
            mem = StepLadder(
                state.MemoryLevel,
                snapshot.WorkingSetBytes.CanExertPressure,
                snapshot.WorkingSetBytes.CanExertPressure ? snapshot.WorkingSetBytes.Value : 0,
                config.EngageFactor * config.MemoryBudgetBytes,
                config.EmergencyFactor * config.MemoryBudgetBytes,
                config.ReleaseFactor * config.MemoryBudgetBytes,
                config.EngageDwellMs, config.EmergencyDwellMs, config.ReleaseDwellMs,
                state.MemBrakeSince, state.MemEmergencySince, state.MemReleaseSince, now);
        }

        var level = Max(conn.level, mem.level);
        var connPressure = conn.level != BrakeLevel.Normal;
        var memPressure = mem.level != BrakeLevel.Normal;

        // §2.5 LOAD-BEARING lever selection.
        //  * connection pressure => -j ONLY; speed contributions SUPPRESSED.
        //  * memory pressure => configured levers; suppressed if connection pressure co-exists.
        //  * Normal => no contribution.
        IReadOnlyDictionary<string, long> contributions;
        if (connPressure)
            contributions = ContributionsFor(level, conn.level, config, connectionPressure: true);
        else if (memPressure)
            contributions = ContributionsFor(level, mem.level, config, connectionPressure: false);
        else
            contributions = WatchdogResult.NoContributions;

        var reason = level == BrakeLevel.Normal
            ? (diskPressure
                ? $"disk_reserve_low:available={availableDisk},reserve={config.DiskReserveBytes}"
                : "pressure_clear")
            : connPressure ? $"connection_{conn.level.ToString().ToLowerInvariant()}:observed={observed},budget={budget}"
            : $"memory_{mem.level.ToString().ToLowerInvariant()}:observed={snapshot.WorkingSetBytes.Value},budget={config.MemoryBudgetBytes}";

        // E-84-09 (pending AD-84-02 ratification): a full audit trail records
        // protection regained as well as lost. A level change takes precedence;
        // otherwise Unknown entry, restoration, then over-subscription.
        var restored = state.LastUnknownSignals is { Length: > 0 } && unknown.Count == 0;
        // AD-84-02 ¶4: emit ALL genuine state changes in one evaluation. At
        // evaluation 7 of S3 the Brake engage and the working-set Unknown entry
        // coincide — both are real, so both are emitted (no silent drop).
        var kinds = new List<string>(3);
        if (level != state.Level) kinds.Add("watchdog.level_changed");
        if (unknown.Count > 0) kinds.Add("watchdog.signal_unknown");
        if (restored) kinds.Add("watchdog.signal_restored");
        if (overSubscribed) kinds.Add("watchdog.over_subscribed");
        if (diskPressure) kinds.Add("watchdog.disk_pressure");
        string? journal = kinds.Count == 0 ? null : kinds[0];

        var next = state with
        {
            Level = level,
            ConnectionLevel = conn.level,
            MemoryLevel = mem.level,
            ConnBrakeSince = conn.brakeSince,
            ConnEmergencySince = conn.emergencySince,
            ConnReleaseSince = conn.releaseSince,
            MemBrakeSince = mem.brakeSince,
            MemEmergencySince = mem.emergencySince,
            MemReleaseSince = mem.releaseSince,
            LastUnknownSignals = unknown.Count == 0 ? null : unknown.ToArray()
        };

        return new WatchdogResult(coverageStatus, scope, level, conn.level, mem.level,
            connPressure, memPressure, contributions, reason, next,
            overSubscribed, unknown, journal, observed, budget, ageMs,
            kinds.Count == 0 ? null : kinds.ToArray(), diskPressure, availableDisk);
    }

    // -j for connection pressure; configured speed caps for memory pressure.
    private static IReadOnlyDictionary<string, long> ContributionsFor(
        BrakeLevel effectiveLevel, BrakeLevel ladderLevel, WatchdogConfig config, bool connectionPressure)
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        if (connectionPressure)
        {
            var j = ladderLevel == BrakeLevel.Emergency ? config.EmergencyMaxConcurrent : config.BrakeMaxConcurrent;
            if (j >= 1) values[OptionConcurrent] = j; // raw integer, no suffix
            return values;
        }
        // Memory ladder: speed caps only (config has no memory -j lever in v1).
        var cap = ladderLevel == BrakeLevel.Emergency
            ? config.MemoryEmergencyDownloadBytes : config.MemoryBrakeDownloadBytes;
        if (cap > 0) values[OptionDownload] = cap;
        return values;
    }

    // §2.7: graduated engage with dwell + hysteresis; stepwise release only.
    // The deadband between release and engage holds the current level, which is
    // what bounds transitions under sustained jitter (S1).
    private static (BrakeLevel level, DateTimeOffset? brakeSince, DateTimeOffset? emergencySince, DateTimeOffset? releaseSince)
        StepLadder(
            BrakeLevel current,
            bool available,
            double value,
            double engageThreshold,
            double emergencyThreshold,
            double releaseThreshold,
            int engageDwellMs,
            int emergencyDwellMs,
            int releaseDwellMs,
            DateTimeOffset? brakeSince,
            DateTimeOffset? emergencySince,
            DateTimeOffset? releaseSince,
            DateTimeOffset now)
    {
        if (!available) return (BrakeLevel.Normal, null, null, null); // no evidence => no pressure

        if (value >= emergencyThreshold)
        {
            var es = emergencySince ?? now;
            var bs = brakeSince ?? now;
            var next = now - es >= TimeSpan.FromMilliseconds(emergencyDwellMs) ? BrakeLevel.Emergency
                     : now - bs >= TimeSpan.FromMilliseconds(engageDwellMs) ? BrakeLevel.Brake
                     : current;
            return (next, bs, es, null);
        }

        if (value >= engageThreshold)
        {
            var bs = brakeSince ?? now;
            var next = now - bs >= TimeSpan.FromMilliseconds(engageDwellMs) ? BrakeLevel.Brake : current;
            if (current == BrakeLevel.Emergency) next = BrakeLevel.Emergency; // release only below release factor
            return (next, bs, null, null);
        }

        if (value <= releaseThreshold)
        {
            var rs = releaseSince ?? now;
            var next = current;
            if (now - rs >= TimeSpan.FromMilliseconds(releaseDwellMs))
                next = current switch
                {
                    BrakeLevel.Emergency => BrakeLevel.Brake,   // stepwise: never skip a level
                    BrakeLevel.Brake => BrakeLevel.Normal,
                    _ => BrakeLevel.Normal
                };
            return (next, null, null, rs);
        }

        // Deadband (release < value < engage): hold, reset all dwell counters.
        return (current, null, null, null);
    }

    private static BrakeLevel Max(BrakeLevel a, BrakeLevel b) => a >= b ? a : b;

    private static WatchdogResult Inert(ResourceSnapshot snapshot, WatchdogConfig config,
        WatchdogDwellState state, int ageMs, string reason, WatchdogStatus status, string? journal)
    {
        var scope = new CoverageScope(config.EnabledLadders, Array.Empty<string>(), Array.Empty<string>());
        return new WatchdogResult(status, scope, BrakeLevel.Normal, BrakeLevel.Normal, BrakeLevel.Normal,
            false, false, WatchdogResult.NoContributions, reason, state, false,
            Array.Empty<string>(), journal, snapshot.ObservedConnections, config.ConnectionBudget, ageMs);
    }
}
