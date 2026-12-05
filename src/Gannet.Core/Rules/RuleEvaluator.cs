using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Gannet.Core.Engine;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §2.5): pure, single-pass evaluator.
//   (RuleSnapshot, Ruleset, now) -> EvaluationResult
// No I/O, no RPC, no uninjected clock reads. First-match-wins per torrent by order;
// at most one action request per torrent; no chaining; deterministic. All reasons
// from the §2.8 set. Truth of a predicate is TriBool; a rule fires only on True.

public sealed record RuleDecision(
    string TorrentId,
    string? RuleId,
    RuleAction? Action,
    IReadOnlyDictionary<string, string> Parameters,
    string Reason,
    IReadOnlyList<string> MatchedPredicateIds,
    IReadOnlyDictionary<string, string> FactValues,
    bool DryRun,
    TorrentAutonomyLevel Autonomy = TorrentAutonomyLevel.AskFirst,
    TriBool Privacy = TriBool.Unknown);

public sealed record EvaluationResult(
    ImmutableArray<RuleDecision> Decisions,
    ImmutableDictionary<string, long> CapContributions);

public static class RuleEvaluator
{
    public static EvaluationResult Evaluate(RuleSnapshot snapshot, Ruleset ruleset, DateTimeOffset now)
    {
        var decisions = ImmutableArray.CreateBuilder<RuleDecision>();
        var contributions = ImmutableDictionary.CreateBuilder<string, long>();

        if (snapshot.IsStale(now))
        {
            foreach (var t in snapshot.Torrents)
                decisions.Add(new RuleDecision(t.TorrentId, null, null,
                    EmptyParams(), "stale_facts", Array.Empty<string>(), EmptyValues(), ruleset.DryRun));
            return new EvaluationResult(decisions.ToImmutable(), contributions.ToImmutable());
        }
        if (!ruleset.MasterEnabled)
        {
            foreach (var t in snapshot.Torrents)
                decisions.Add(new RuleDecision(t.TorrentId, null, null,
                    EmptyParams(), "no_match", Array.Empty<string>(), EmptyValues(), ruleset.DryRun));
            return new EvaluationResult(decisions.ToImmutable(), contributions.ToImmutable());
        }

        var ordered = ruleset.Rules.Where(r => r.Enabled).OrderBy(r => r.Order).ToArray();

        foreach (var t in snapshot.Torrents)
        {
            var factValues = SnapshotValues(t, snapshot.Environment);
            Rule? matched = null;
            var matchedPreds = new List<string>();

            foreach (var rule in ordered)
            {
                if (!rule.Scope.Matches(t.LaneId, t.IsPrivate, t.DerivedLifecycle ?? t.Status)) continue;
                var (truth, preds) = EvaluateWhen(rule.When, t, snapshot.Environment);
                if (truth == TriBool.True)
                {
                    matched = rule;
                    matchedPreds = preds;
                    break; // first-match-wins, at most one action per torrent
                }
                if (truth == TriBool.Unknown && matched is null)
                {
                    // Unknown never fires; remember the reason but keep looking for a True rule.
                    matchedPreds = preds;
                }
            }

            if (matched is null)
            {
                var reason = matchedPreds.Count > 0 ? "unknown_fact" : "no_match";
                decisions.Add(new RuleDecision(t.TorrentId, null, null, EmptyParams(), reason,
                    matchedPreds, factValues, ruleset.DryRun));
                continue;
            }

            // Conflicts: if a later rule would take an opposite action, journal both ids in
            // the reason (deterministic by order). No chaining: we never re-evaluate on effects.
            var conflict = ordered.FirstOrDefault(r => r.Enabled && r.Id != matched!.Id
                && r.Order > matched.Order && IsOpposite(r.Then.Action, matched.Then.Action)
                && EvaluateWhen(r.When, t, snapshot.Environment).Item1 == TriBool.True);
            var reasonText = conflict is not null ? $"matched;conflict:{matched.Id},{conflict.Id}" : "matched";

            decisions.Add(new RuleDecision(t.TorrentId, matched.Id, matched.Then.Action,
                matched.Then.Parameters, reasonText, matchedPreds, factValues, ruleset.DryRun,
                matched.Autonomy, t.IsPrivate));
        }

        // §2.8: DryRun makes NO contribution and takes no action; decisions still journal
        // with would_do, but the composed cap set stays empty.
        if (ruleset.DryRun)
            return new EvaluationResult(decisions.ToImmutable(), contributions.ToImmutable());

        // Global-cap rules compose into a single MEDIUM contribution by ordered
        // first-non-zero fall-through (mirrors 0.82 §2.3, reviewer B21/C-83-05).
        foreach (var rule in ordered.Where(r => r.Then.Action == RuleAction.ContributeGlobalCap))
        {
            if (rule.Then.Parameters.Count == 0) continue;
            foreach (var (option, raw) in rule.Then.Parameters)
            {
                if (contributions.ContainsKey(option)) continue; // first non-zero already set
                if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0)
                    contributions[option] = v;
            }
        }

        return new EvaluationResult(decisions.ToImmutable(), contributions.ToImmutable());
    }

    private static bool IsOpposite(RuleAction a, RuleAction b)
        => (a == RuleAction.Pause && b == RuleAction.Resume) || (a == RuleAction.Resume && b == RuleAction.Pause);

    private static (TriBool, List<string>) EvaluateWhen(RuleWhen when, TorrentFactSnapshot t, EnvironmentFactSnapshot env)
    {
        var results = new List<TriBool>();
        var predIds = new List<string>();
        foreach (var p in when.Predicates)
        {
            predIds.Add($"{p.Fact}:{p.Op}:{p.Value}");
            results.Add(EvaluatePredicate(p, t, env));
        }
        var combined = when.Mode == RuleScopeMode.All ? Kleene.All(results.ToArray()) : Kleene.Any(results.ToArray());
        return (combined, predIds);
    }

    private static TriBool EvaluatePredicate(RulePredicate p, TorrentFactSnapshot t, EnvironmentFactSnapshot env)
        => p.Fact switch
        {
            RuleFact.Status => CompareString(t.Status, p),
            RuleFact.IsSeeder => CompareTri(t.IsSeeder, p),
            RuleFact.DownloadSpeed => CompareLong(t.DownloadSpeedKnown == TriBool.True, t.DownloadSpeed, p),
            RuleFact.UploadSpeed => CompareLong(t.UploadSpeedKnown == TriBool.True, t.UploadSpeed, p),
            RuleFact.ProgressPercent => CompareDouble(t.ProgressKnown == TriBool.True, t.ProgressPercent, p),
            RuleFact.Ratio => CompareDouble(t.RatioKnown == TriBool.True, t.Ratio, p),
            RuleFact.NumSeeders => CompareLong(t.NumSeedersKnown == TriBool.True, t.NumSeeders, p),
            RuleFact.NumConnections => CompareLong(t.NumConnectionsKnown == TriBool.True, t.NumConnections, p),
            RuleFact.ErrorCode => CompareLong(t.ErrorCodeKnown == TriBool.True, t.ErrorCode, p),
            RuleFact.IsPrivate => CompareTri(t.IsPrivate, p),
            RuleFact.Lane => CompareString(t.LaneId, p),
            RuleFact.HoldReason => CompareString(t.HoldReasonKnown == TriBool.True ? t.HoldReason.ToString() : null, p),
            RuleFact.ActiveCount => CompareLong(true, env.ActiveCount, p),
            RuleFact.TotalDownloadSpeed => CompareLong(true, env.TotalDownloadSpeed, p),
            RuleFact.TotalUploadSpeed => CompareLong(true, env.TotalUploadSpeed, p),
            RuleFact.EngineRunning => CompareTri(env.EngineRunning, p),
            RuleFact.AdapterType => CompareString(env.AdapterType, p),
            RuleFact.Metered => CompareTri(env.Metered, p),
            RuleFact.OnBattery => CompareTri(env.OnBattery, p),
            RuleFact.ForegroundApp => CompareString(env.ForegroundApp, p),
            _ => TriBool.Unknown
        };

    private static TriBool CompareString(string? actual, RulePredicate p)
    {
        if (actual is null) return TriBool.Unknown;
        return p.Op switch
        {
            RuleOp.Eq => Kleene.FromBool(string.Equals(actual, p.Value, StringComparison.OrdinalIgnoreCase)),
            RuleOp.Ne => Kleene.FromBool(!string.Equals(actual, p.Value, StringComparison.OrdinalIgnoreCase)),
            RuleOp.In => Kleene.FromBool(p.Values.Any(v => string.Equals(actual, v, StringComparison.OrdinalIgnoreCase))),
            RuleOp.NotIn => Kleene.FromBool(!p.Values.Any(v => string.Equals(actual, v, StringComparison.OrdinalIgnoreCase))),
            _ => TriBool.Unknown
        };
    }

    private static TriBool CompareTri(TriBool actual, RulePredicate p)
    {
        if (actual == TriBool.Unknown) return TriBool.Unknown;
        var want = p.Value.Trim().ToLowerInvariant() switch
        {
            "true" or "1" or "yes" => true,
            "false" or "0" or "no" => false,
            _ => (bool?)null
        };
        if (want is null) return TriBool.Unknown;
        var truth = Kleene.FromBool(actual == TriBool.True);
        return p.Op switch
        {
            RuleOp.Eq => Kleene.FromBool(truth == Kleene.FromBool(want.Value)),
            RuleOp.Ne => Kleene.FromBool(truth != Kleene.FromBool(want.Value)),
            _ => TriBool.Unknown
        };
    }

    private static TriBool CompareLong(bool known, long actual, RulePredicate p)
    {
        if (!known) return TriBool.Unknown;
        if (!long.TryParse(p.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var want)) return TriBool.Unknown;
        return p.Op switch
        {
            RuleOp.Eq => Kleene.FromBool(actual == want),
            RuleOp.Ne => Kleene.FromBool(actual != want),
            RuleOp.Lt => Kleene.FromBool(actual < want),
            RuleOp.Le => Kleene.FromBool(actual <= want),
            RuleOp.Gt => Kleene.FromBool(actual > want),
            RuleOp.Ge => Kleene.FromBool(actual >= want),
            _ => TriBool.Unknown
        };
    }

    private static TriBool CompareDouble(bool known, double actual, RulePredicate p)
    {
        if (!known) return TriBool.Unknown;
        if (!double.TryParse(p.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var want)) return TriBool.Unknown;
        return p.Op switch
        {
            RuleOp.Eq => Kleene.FromBool(Math.Abs(actual - want) < 1e-9),
            RuleOp.Ne => Kleene.FromBool(Math.Abs(actual - want) >= 1e-9),
            RuleOp.Lt => Kleene.FromBool(actual < want),
            RuleOp.Le => Kleene.FromBool(actual <= want),
            RuleOp.Gt => Kleene.FromBool(actual > want),
            RuleOp.Ge => Kleene.FromBool(actual >= want),
            _ => TriBool.Unknown
        };
    }

    private static IReadOnlyDictionary<string, string> EmptyParams() => new Dictionary<string, string>();
    private static IReadOnlyDictionary<string, string> EmptyValues() => new Dictionary<string, string>();

    private static IReadOnlyDictionary<string, string> SnapshotValues(TorrentFactSnapshot t, EnvironmentFactSnapshot e)
        => new Dictionary<string, string>
        {
            ["status"] = t.Status ?? "(unknown)",
            ["isSeeder"] = t.IsSeeder.ToString(),
            ["downloadSpeed"] = t.DownloadSpeedKnown == TriBool.True ? t.DownloadSpeed.ToString() : "(unknown)",
            ["uploadSpeed"] = t.UploadSpeedKnown == TriBool.True ? t.UploadSpeed.ToString() : "(unknown)",
            ["progressPercent"] = t.ProgressKnown == TriBool.True ? t.ProgressPercent.ToString("0.00") : "(unknown)",
            ["ratio"] = t.RatioKnown == TriBool.True ? t.Ratio.ToString("0.00") : "(unknown)",
            ["errorCode"] = t.ErrorCodeKnown == TriBool.True ? t.ErrorCode.ToString() : "(unknown)",
            ["isPrivate"] = t.IsPrivate.ToString(),
            ["holdReason"] = t.HoldReasonKnown == TriBool.True ? t.HoldReason.ToString() : "(unknown)",
            ["engineRunning"] = e.EngineRunning.ToString(),
            ["adapterType"] = e.AdapterType ?? "(unknown)",
            ["metered"] = e.Metered.ToString(),
            ["onBattery"] = e.OnBattery.ToString(),
            ["foregroundApp"] = e.ForegroundApp ?? "(unknown)"
        };
}
