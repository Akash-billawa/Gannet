using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Rules; // TriBool / Kleene reused from F18.

namespace Gannet.Core.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, §2.3–§2.6, R-85-10/11/17/24):
// PURE deterministic evaluator.
//   (BalanceSnapshot, BalanceConfig, BalanceDwellState, now) -> BalanceResult
// No I/O, no RPC, no uninjected clock reads. Dwell counters are injected state,
// passed in and returned. Mirrors the 0.84 F25 BrakeEvaluator shape.

public sealed record BalanceDwellState(
    BalanceLevel Level = BalanceLevel.Normal,       // effective level, used by stale hold
    DateTimeOffset? PoorSince = null,
    DateTimeOffset? ReleaseSince = null,
    DateTimeOffset? StaleSince = null,
    // E-84-09 / AD-85-01: carried so the evaluator can emit balance.signal_restored
    // when a previously-Unknown required signal becomes Available again.
    string[]? LastUnknownSignals = null)
{
    public static BalanceDwellState Initial => new();
}

public sealed record BalanceResult(
    BalanceStatus Status,
    CoverageScope CoverageScope,
    BalanceLevel Level,
    IReadOnlyDictionary<string, long> Contributions,
    SwarmQuality Score,
    double? SeedRatio,
    double? UploadBalance,
    long ObservedActiveTorrents,
    string Reason,
    BalanceDwellState NextState,
    IReadOnlyList<string> UnknownSignals,
    string? JournalEventKind,
    int SnapshotAgeMs,
    // AD-84-02 ¶4 / AD-85-01: a level change AND a signal-health change are both
    // real and must both be journaled when they coincide; neither takes precedence.
    IReadOnlyList<string>? JournalEventKinds = null)
{
    // Every consumer that cannot handle multiple kinds still sees the first.
    public IReadOnlyList<string> AllJournalKinds => JournalEventKinds
        ?? (JournalEventKind is null ? Array.Empty<string>() : new[] { JournalEventKind });

    public bool HasContribution(string option) => Contributions.ContainsKey(option);

    public static readonly IReadOnlyDictionary<string, long> NoContributions =
        new Dictionary<string, long>(StringComparer.Ordinal);
}

public static class BalanceEvaluator
{
    // The single live global lever. AD-85-01: the controller writes -j ONLY via
    // CautiousMaxConcurrent / RestrictedMaxConcurrent. No per-torrent option,
    // no speed cap, no new apply path.
    public const string OptionConcurrent = "max-concurrent-downloads";

    public static BalanceResult Evaluate(
        BalanceSnapshot snapshot,
        BalanceConfig config,
        BalanceDwellState state,
        DateTimeOffset now)
    {
        var ageMs = (int)Math.Max(0, (now - snapshot.BuiltAtUtc).TotalMilliseconds);

        // §2.1 / R-85-07: invalid config => inert, never clamp.
        if (!config.IsValid)
            return Inert(snapshot, config, state, ageMs, "invalid_config",
                BalanceStatus.NotMonitoring, "balance.invalid_store");

        // §4 / R-85-43: master off => unregister + remove contribution (inert).
        if (!config.MasterEnabled)
            return Inert(snapshot, config, state, ageMs, "master_off", BalanceStatus.Idle, null);

        // §2.3 / R-85-15: engine not running => Idle, Normal, no contribution.
        if (snapshot.EngineRunning == TriBool.False)
            return Inert(snapshot, config, state, ageMs, "engine_idle", BalanceStatus.Idle, null);
        if (snapshot.EngineRunning == TriBool.Unknown)
            return Inert(snapshot, config, state, ageMs, "engine_unknown",
                BalanceStatus.NotMonitoring, "balance.signal_unknown");

        // §2.3: coverage travels with status. Any required signal that is not
        // Available is reported honestly; an Unknown signal exerts NO pressure.
        var required = BalanceConfig.RequiredSignals;
        var unknown = new List<string>();
        var hasStale = false;
        void Check(string name, SignalSample s)
        {
            if (!required.Contains(name, StringComparer.OrdinalIgnoreCase) || s.IsAvailable) return;
            if (s.IsStale) hasStale = true;
            unknown.Add($"{name}:{(s.IsStale ? "stale" : "unknown")}");
        }
        Check("seeders", snapshot.Seeders);
        Check("connections", snapshot.Connections);
        Check("uploadSpeed", snapshot.UploadSpeed);
        Check("downloadSpeed", snapshot.DownloadSpeed);
        Check("activeTorrents", snapshot.ActiveTorrents);

        var scope = new CoverageScope(new[] { "seed_ratio", "upload_balance", "active_torrents" },
            required, unknown);

        BalanceStatus coverageStatus = unknown.Count == 0 ? BalanceStatus.Healthy
            : unknown.Count >= required.Count ? BalanceStatus.NotMonitoring
            : BalanceStatus.Degraded;

        // R-85-19 / R-85-21: derivations come from the frozen snapshot only.
        var seedRatio = snapshot.SeedRatio;
        var uploadBalance = snapshot.UploadBalance;
        var activeTorrents = snapshot.ActiveTorrentsValue;

        // §2.3 stale core => hold for StaleHoldMs, then release to Normal with
        // reason stale_release. Bounded, deterministic (R-85-14).
        if (snapshot.IsCoreStale(now))
        {
            var staleSince = state.StaleSince ?? now;
            var heldFor = now - staleSince;
            var nextStaleState = state with { StaleSince = staleSince };
            if (heldFor >= TimeSpan.FromMilliseconds(config.StaleHoldMs))
            {
                var released = state.Level != BalanceLevel.Normal;
                return new BalanceResult(coverageStatus, scope, BalanceLevel.Normal,
                    BalanceResult.NoContributions, SwarmQuality.Good, seedRatio, uploadBalance,
                    activeTorrents ?? 0, "stale_release",
                    nextStaleState with { Level = BalanceLevel.Normal, PoorSince = null,
                        ReleaseSince = null, StaleSince = null },
                    unknown, released ? "balance.stale_release" : null, ageMs);
            }
            var heldLevel = state.Level;
            var heldContributions = heldLevel == BalanceLevel.Normal
                ? BalanceResult.NoContributions
                : ContributionsFor(heldLevel, config);
            return new BalanceResult(coverageStatus, scope, heldLevel, heldContributions,
                SwarmQuality.Mixed, seedRatio, uploadBalance, activeTorrents ?? 0, "stale_hold",
                nextStaleState, unknown, null, ageMs);
        }

        // §2.4 / AD-85-01 ¶6 scoring. A metric that cannot be compared (Unknown)
        // exerts no pressure: it is simply absent from the good/poor tallies.
        var poorCount = 0;
        var goodCount = 0;
        var metricCount = 0;

        if (seedRatio is double sr)
        {
            metricCount++;
            if (sr < config.PoorSeedRatio) poorCount++;
            else if (sr >= config.GoodSeedRatio) goodCount++;
        }
        if (uploadBalance is double ub)
        {
            metricCount++;
            if (ub < BalanceFacts.PoorUploadBalance) poorCount++;
            else goodCount++;
        }
        if (activeTorrents is long at)
        {
            metricCount++;
            if (at > BalanceFacts.ActiveTorrentsPoorThreshold) poorCount++;
            else goodCount++;
        }

        // Good requires ALL THREE metrics to be classifiably good. A seed ratio
        // inside the Poor..Good deadband is Neutral, so it yields Mixed (which
        // holds the level and resets dwell) — never a spurious Good/engagement.
        var score = poorCount > 0 ? SwarmQuality.Poor
            : metricCount == 3 && goodCount == 3 ? SwarmQuality.Good
            : SwarmQuality.Mixed;

        // §2.5 ladder. Poor engages (with dwell + hysteresis), Good releases one
        // step per evaluation once the release dwell is satisfied, Mixed is the
        // deadband that holds the current level and resets the dwell counters.
        BalanceLevel level;
        DateTimeOffset? poorSince;
        DateTimeOffset? releaseSince;
        var manyTorrents = activeTorrents is long n && n > BalanceFacts.ActiveTorrentsPoorThreshold;

        if (score == SwarmQuality.Poor)
        {
            poorSince = state.PoorSince ?? now;
            if (now - poorSince >= TimeSpan.FromMilliseconds(config.EngageDwellMs))
                level = manyTorrents ? BalanceLevel.Restricted
                    : state.Level == BalanceLevel.Normal ? BalanceLevel.Cautious : state.Level;
            else
                level = state.Level;
            releaseSince = null;
        }
        else if (score == SwarmQuality.Good)
        {
            releaseSince = state.ReleaseSince ?? now;
            level = state.Level;
            if (now - releaseSince >= TimeSpan.FromMilliseconds(config.ReleaseDwellMs))
                level = state.Level switch
                {
                    BalanceLevel.Restricted => BalanceLevel.Cautious, // stepwise, never skip
                    BalanceLevel.Cautious => BalanceLevel.Normal,
                    _ => BalanceLevel.Normal
                };
            poorSince = null;
        }
        else
        {
            // Deadband: hold, reset all engagement/release counters (no flap).
            level = state.Level;
            poorSince = null;
            releaseSince = null;
        }

        var contributions = level == BalanceLevel.Normal
            ? BalanceResult.NoContributions
            : ContributionsFor(level, config);

        var reason = level == BalanceLevel.Normal ? "quality_clear"
            : score == SwarmQuality.Poor
                ? $"poor:seedRatio={Fmt(seedRatio)},uploadBalance={Fmt(uploadBalance)},activeTorrents={activeTorrents?.ToString() ?? "unknown"}"
                : $"{level.ToString().ToLowerInvariant()}:seedRatio={Fmt(seedRatio)},uploadBalance={Fmt(uploadBalance)},activeTorrents={activeTorrents?.ToString() ?? "unknown"}";

        var restored = state.LastUnknownSignals is { Length: > 0 } && unknown.Count == 0;
        var kinds = new List<string>(4);
        if (level != state.Level) kinds.Add("balance.level_changed");
        if (unknown.Count > 0) kinds.Add("balance.signal_unknown");
        if (hasStale) kinds.Add("balance.signal_stale");
        if (restored) kinds.Add("balance.signal_restored");

        var next = state with
        {
            Level = level,
            PoorSince = poorSince,
            ReleaseSince = releaseSince,
            StaleSince = null,
            LastUnknownSignals = unknown.Count == 0 ? null : unknown.ToArray()
        };

        return new BalanceResult(coverageStatus, scope, level, contributions, score,
            seedRatio, uploadBalance, activeTorrents ?? 0, reason, next, unknown,
            kinds.Count == 0 ? null : kinds[0], ageMs,
            kinds.Count == 0 ? null : kinds.ToArray());
    }

    // -j only, raw integer, no suffix. Normal => no contribution (SOFT 0/omit).
    private static IReadOnlyDictionary<string, long> ContributionsFor(BalanceLevel level, BalanceConfig config)
    {
        var j = level == BalanceLevel.Restricted
            ? config.RestrictedMaxConcurrent : config.CautiousMaxConcurrent;
        if (j < 1) return BalanceResult.NoContributions;
        return new Dictionary<string, long>(StringComparer.Ordinal) { [OptionConcurrent] = j };
    }

    private static string Fmt(double? value) => value switch
    {
        null => "unknown",
        double.MaxValue => "high",
        _ => value.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
    };

    private static BalanceResult Inert(BalanceSnapshot snapshot, BalanceConfig config,
        BalanceDwellState state, int ageMs, string reason, BalanceStatus status, string? journal)
    {
        var scope = new CoverageScope(new[] { "seed_ratio", "upload_balance", "active_torrents" },
            Array.Empty<string>(), Array.Empty<string>());
        return new BalanceResult(status, scope, BalanceLevel.Normal,
            BalanceResult.NoContributions, SwarmQuality.Mixed, snapshot.SeedRatio,
            snapshot.UploadBalance, snapshot.ActiveTorrentsValue ?? 0, reason, state,
            Array.Empty<string>(), journal, ageMs);
    }
}
