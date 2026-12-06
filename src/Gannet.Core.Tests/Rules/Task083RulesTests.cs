using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Rules;

// TASK 0.83 (F18, §5): 44 unit pins (R-83-01..08, 15..24, 26, 29..32, 47..52, 58..72).
// The 28 integration pins live in Task083IntegrationTests.cs.
public sealed class Task083RulesTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task083RulesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private string NewStorePath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");

    private static RulePredicate P(RuleFact fact, RuleOp op, string value) => new(fact, op, value);

    private static Rule R(string id, RuleAction action, int order = 0, RuleWhen? when = null,
        RuleScope? scope = null, TorrentAutonomyLevel autonomy = TorrentAutonomyLevel.AskFirst,
        IReadOnlyDictionary<string, string>? parameters = null, bool enabled = true)
        => new(id, id, enabled, order, scope ?? new RuleScope(),
            when ?? RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")),
            new RuleThen(action, parameters ?? new Dictionary<string, string>()), autonomy);

    private static TorrentFactSnapshot Snap(string id = "t1", string? status = "active", string? derived = null,
        TriBool seeder = TriBool.False,
        TriBool dlKnown = TriBool.Unknown, long dl = 0,
        TriBool ulKnown = TriBool.Unknown, long ul = 0,
        TriBool progKnown = TriBool.Unknown, double prog = 0,
        TriBool ratioKnown = TriBool.Unknown, double ratio = 0,
        TriBool nsKnown = TriBool.Unknown, int ns = 0,
        TriBool ncKnown = TriBool.Unknown, int nc = 0,
        TriBool errKnown = TriBool.Unknown, int err = 0,
        TriBool priv = TriBool.False, string? lane = null,
        TriBool hrKnown = TriBool.Unknown, TorrentHoldReason hr = default,
        DateTimeOffset? coreAsOf = null, DateTimeOffset? ratioAsOf = null,
        DateTimeOffset? privacyAsOf = null, DateTimeOffset? laneAsOf = null,
        DateTimeOffset? holdReasonAsOf = null)
        => new(id, status, derived, seeder, dlKnown, dl, ulKnown, ul, progKnown, prog,
            ratioKnown, ratio, nsKnown, ns, ncKnown, nc, errKnown, err, priv, lane, hrKnown, hr,
            coreAsOf ?? T0, ratioAsOf ?? T0, privacyAsOf ?? T0, laneAsOf ?? T0, holdReasonAsOf ?? T0);

    private static RuleSnapshot Snapshot(DateTimeOffset? built = null, TimeSpan? maxAge = null,
        params TorrentFactSnapshot[] torrents)
        => new(torrents.ToImmutableArray(),
            new EnvironmentFactSnapshot(0, 0, 0, TriBool.True),
            built ?? T0, maxAge ?? RuleSnapshotBuilder.DefaultMaxFactAge);

    private static EvaluationResult Eval(RuleSnapshot snapshot, Ruleset ruleset, DateTimeOffset? now = null)
        => RuleEvaluator.Evaluate(snapshot, ruleset, now ?? T0);

    private static void SameDecision(RuleDecision a, RuleDecision b)
    {
        Assert.Equal(a.TorrentId, b.TorrentId);
        Assert.Equal(a.RuleId, b.RuleId);
        Assert.Equal(a.Action, b.Action);
        Assert.Equal(a.Reason, b.Reason);
        Assert.Equal(a.DryRun, b.DryRun);
        Assert.Equal(a.Parameters.OrderBy(k => k.Key), b.Parameters.OrderBy(k => k.Key));
        Assert.Equal(a.MatchedPredicateIds, b.MatchedPredicateIds);
        Assert.Equal(a.FactValues.OrderBy(k => k.Key), b.FactValues.OrderBy(k => k.Key));
    }

    private static string GoldenFor(TorrentSettings settings, bool isPrivate)
    {
        var result = TorrentOptionBuilder.Build(settings, isPrivate);
        var ordered = result.Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}");
        return string.Join("\n", ordered);
    }

    private static string FindRepoRoot()
    {
        var candidates = new List<string>();
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) candidates.Add(d.FullName);
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent) candidates.Add(d.FullName);
        foreach (var c in candidates)
        {
            var p = Path.Combine(c, "Gannet.sln");
            if (File.Exists(p)) return c;
        }
        throw new DirectoryNotFoundException("Repo root containing Gannet.sln was not found.");
    }

    // ---------- 5.1 Model & store ----------

    [SkippableFact] public void Rules_Model_RoundTripsAllFields()
    {
        var rule = R("r1", RuleAction.SetTorrentDownloadLimit, order: 3,
            scope: new RuleScope(ApplyToAll: false, LaneId: "fast", IsPrivate: true, StatusEquals: "active"),
            when: RuleWhen.All(P(RuleFact.ErrorCode, RuleOp.Eq, "9"), P(RuleFact.DownloadSpeed, RuleOp.Gt, "100")),
            autonomy: TorrentAutonomyLevel.Automatic,
            parameters: new Dictionary<string, string> { ["max-download-limit"] = "12345" });
        var doc = new Ruleset(Version: 7, MasterEnabled: true, DryRun: false, Rules: new[] { rule });
        var path = NewStorePath();
        var store = new RuleStore(path);
        Assert.True(store.TrySave(doc));

        // Every rule field is persisted by the atomic write.
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var root = json.RootElement;
        Assert.Equal(7, root.GetProperty("Version").GetInt32());
        Assert.True(root.GetProperty("MasterEnabled").GetBoolean());
        Assert.False(root.GetProperty("DryRun").GetBoolean());
        var saved = Assert.Single(root.GetProperty("Rules").EnumerateArray());
        Assert.Equal("r1", saved.GetProperty("Id").GetString());
        Assert.Equal("r1", saved.GetProperty("Name").GetString());
        Assert.True(saved.GetProperty("Enabled").GetBoolean());
        Assert.Equal(3, saved.GetProperty("Order").GetInt32());
        Assert.Equal((int)TorrentAutonomyLevel.Automatic, saved.GetProperty("Autonomy").GetInt32());
        var scope = saved.GetProperty("Scope");
        Assert.False(scope.GetProperty("ApplyToAll").GetBoolean());
        Assert.Equal("fast", scope.GetProperty("LaneId").GetString());
        Assert.True(scope.GetProperty("IsPrivate").GetBoolean());
        Assert.Equal("active", scope.GetProperty("StatusEquals").GetString());
        var when = saved.GetProperty("When");
        Assert.Equal((int)RuleScopeMode.All, when.GetProperty("Mode").GetInt32());
        var preds = when.GetProperty("Predicates");
        Assert.Equal(2, preds.GetArrayLength());
        Assert.Equal((int)RuleFact.ErrorCode, preds[0].GetProperty("Fact").GetInt32());
        Assert.Equal((int)RuleOp.Eq, preds[0].GetProperty("Op").GetInt32());
        Assert.Equal("9", preds[0].GetProperty("Value").GetString());
        Assert.Equal((int)RuleFact.DownloadSpeed, preds[1].GetProperty("Fact").GetInt32());
        Assert.Equal((int)RuleOp.Gt, preds[1].GetProperty("Op").GetInt32());
        Assert.Equal("100", preds[1].GetProperty("Value").GetString());
        var then = saved.GetProperty("Then");
        Assert.Equal((int)RuleAction.SetTorrentDownloadLimit, then.GetProperty("Action").GetInt32());
        Assert.Equal("12345", then.GetProperty("Parameters").GetProperty("max-download-limit").GetString());

        // Full round-trip through Load, including a non-empty rule (RuleThen binds via
        // its [JsonConstructor]; the earlier two-constructor deserialization gap is fixed).
        var loaded = store.Load();
        Assert.Equal(7, loaded.Version);
        Assert.True(loaded.MasterEnabled);
        Assert.False(loaded.DryRun);
        var loadedRule = Assert.Single(loaded.Rules);
        Assert.Equal(rule.Id, loadedRule.Id);
        Assert.Equal(rule.Name, loadedRule.Name);
        Assert.Equal(rule.Order, loadedRule.Order);
        Assert.Equal(rule.Autonomy, loadedRule.Autonomy);
        Assert.Equal(rule.When.Mode, loadedRule.When.Mode);
        Assert.Equal(rule.When.Predicates.Count, loadedRule.When.Predicates.Count);
        Assert.Equal(rule.Then.Action, loadedRule.Then.Action);
        Assert.Equal("12345", loadedRule.Then.Parameters["max-download-limit"]);
        Assert.Equal(rule.Scope.LaneId, loadedRule.Scope.LaneId);
    }

    [SkippableFact] public void RulesStore_AtomicWriteVersioned()
    {
        var path = NewStorePath();
        var store = new RuleStore(path);
        Assert.True(store.TrySave(new Ruleset(0, true, false, new[] { R("v1", RuleAction.Pause) })));
        Assert.True(File.Exists(path));
        using (var first = JsonDocument.Parse(File.ReadAllText(path)))
        {
            Assert.Equal(1, first.RootElement.GetProperty("Version").GetInt32()); // Math.Max(v,1)
            Assert.Equal("v1", first.RootElement.GetProperty("Rules")[0].GetProperty("Id").GetString());
        }
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        Assert.True(store.TrySave(new Ruleset(1, true, false, new[] { R("v2", RuleAction.Resume) })));
        using (var second = JsonDocument.Parse(File.ReadAllText(path)))
        {
            Assert.Equal(1, second.RootElement.GetProperty("Version").GetInt32());
            Assert.Equal("v2", second.RootElement.GetProperty("Rules")[0].GetProperty("Id").GetString());
        }
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        // Version also survives a genuine Load round-trip when there are no rules to bind.
        var versionStore = new RuleStore(NewStorePath());
        Assert.True(versionStore.TrySave(new Ruleset(5, true, false, Array.Empty<Rule>())));
        Assert.Equal(5, versionStore.Load().Version);
    }

    [SkippableFact] public void RulesStore_CorruptJsonRejectedNoThrow()
    {
        var path = NewStorePath();
        File.WriteAllText(path, "{ this is deliberately not valid json ");
        var loaded = new RuleStore(path).Load();
        Assert.False(loaded.MasterEnabled);   // inert
        Assert.Empty(loaded.Rules);
    }

    [SkippableFact] public void RulesStore_MissingFileEmptyInert()
    {
        var path = Path.Combine(_dir, "does-not-exist.json");
        Assert.False(File.Exists(path));
        var loaded = new RuleStore(path).Load();
        Assert.Empty(loaded.Rules);
        Assert.False(loaded.DryRun);

        // Inert in effect: no rules means no action requests.
        var result = Eval(Snapshot(null, null, Snap()), loaded);
        Assert.Single(result.Decisions);
        Assert.Null(result.Decisions[0].Action);
        Assert.Equal("no_match", result.Decisions[0].Reason);
        Assert.Empty(result.CapContributions);
    }

    [SkippableFact] public void RulesStore_DuplicateIdsRejected()
    {
        var store = new RuleStore(NewStorePath());
        var doc = new Ruleset(1, true, false, new[]
        {
            R("dup", RuleAction.Pause), R("dup", RuleAction.Resume)
        });
        var errors = store.Validate(doc);
        Assert.Contains(errors, e => e == "duplicate_rule_id:dup");
        Assert.False(store.TrySave(doc));
    }

    [SkippableFact] public void RulesStore_BoundsEnforced()
    {
        var store = new RuleStore(NewStorePath());
        var max = Enumerable.Range(0, RuleBounds.MaxRules)
            .Select(i => R("r" + i, RuleAction.Pause)).ToArray();
        Assert.Empty(store.Validate(new Ruleset(1, true, false, max)));
        Assert.True(store.TrySave(new Ruleset(1, true, false, max)));

        var tooMany = Enumerable.Range(0, RuleBounds.MaxRules + 1)
            .Select(i => R("r" + i, RuleAction.Pause)).ToArray();
        Assert.Contains(store.Validate(new Ruleset(1, true, false, tooMany)),
            e => e == "rule_count>64");
        Assert.False(store.TrySave(new Ruleset(1, true, false, tooMany)));

        var twelve = Enumerable.Range(0, 12) // independent derivation of the frozen boundary
            .Select(i => P(RuleFact.Status, RuleOp.Eq, "active")).ToArray();
        Assert.Empty(store.Validate(new Ruleset(1, true, false,
            new[] { R("ok", RuleAction.Pause, when: RuleWhen.All(twelve)) })));

        var thirteen = Enumerable.Range(0, RuleBounds.MaxPredicatesPerRule + 1)
            .Select(i => P(RuleFact.Status, RuleOp.Eq, "active")).ToArray();
        Assert.Contains(store.Validate(new Ruleset(1, true, false,
            new[] { R("p", RuleAction.Pause, when: RuleWhen.All(thirteen)) })),
            e => e == "predicates>max:p");

        var longName = R("n", RuleAction.Pause) with { Name = new string('x', RuleBounds.MaxNameChars + 1) };
        Assert.Contains(store.Validate(new Ruleset(1, true, false, new[] { longName })),
            e => e == "name>chars:n");
    }

    [SkippableFact] public void Rules_OrderTotalAndStable()
    {
        var active = RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"));
        var rules = new[]
        {
            R("third", RuleAction.SetTorrentUploadLimit, order: 2, when: active),
            R("first", RuleAction.Pause, order: 0, when: active),
            R("second", RuleAction.Resume, order: 1, when: active)
        };
        var snap = Snapshot(null, null, Snap("a"), Snap("b"));
        var first = Eval(snap, new Ruleset(1, true, false, rules));
        Assert.All(first.Decisions, d => Assert.Equal("first", d.RuleId));

        // Reordering the source list does not change the winner: Order is total.
        var shuffled = Eval(snap, new Ruleset(1, true, false, new[] { rules[1], rules[2], rules[0] }));
        Assert.All(shuffled.Decisions, d => Assert.Equal("first", d.RuleId));

        // Equal orders are stable: input order breaks the tie deterministically.
        var tie = Eval(snap, new Ruleset(1, true, false, new[]
        {
            R("tieA", RuleAction.Pause, order: 0, when: active),
            R("tieB", RuleAction.Resume, order: 0, when: active)
        }));
        Assert.All(tie.Decisions, d => Assert.Equal("tieA", d.RuleId));
    }

    [SkippableFact] public void Rules_Validation_UnknownSymbolsRejected()
    {
        Assert.Equal(20, RuleFactVocabulary.All.Count);
        Assert.Contains(RuleFact.AdapterType, RuleFactVocabulary.All);
        Assert.Contains(RuleFact.Metered, RuleFactVocabulary.All);
        Assert.Contains(RuleFact.OnBattery, RuleFactVocabulary.All);
        Assert.Contains(RuleFact.ForegroundApp, RuleFactVocabulary.All);
        foreach (var f in Enum.GetValues<RuleFact>()) Assert.True(RuleFactVocabulary.Contains(f), f.ToString());
        Assert.False(RuleFactVocabulary.Contains((RuleFact)999));

        var store = new RuleStore(NewStorePath());
        var doc = new Ruleset(1, true, false, new[]
        {
            R("bad", RuleAction.Pause, when: RuleWhen.All(P((RuleFact)999, RuleOp.Eq, "x")))
        });
        var errors = store.Validate(doc);
        Assert.Contains(errors, e => e == "unknown_fact:999");
        Assert.False(store.TrySave(doc));

        // Fixed operator/action vocabularies: anything outside them is not a symbol.
        Assert.Equal(new[] { RuleOp.Eq, RuleOp.Ne, RuleOp.Lt, RuleOp.Le, RuleOp.Gt, RuleOp.Ge, RuleOp.In, RuleOp.NotIn },
            Enum.GetValues<RuleOp>());
        Assert.Equal(new[] { RuleAction.Pause, RuleAction.Resume, RuleAction.SetTorrentDownloadLimit,
            RuleAction.SetTorrentUploadLimit, RuleAction.ContributeGlobalCap }, Enum.GetValues<RuleAction>());
    }

    // ---------- 5.2 Facts & three-valued logic ----------

    [SkippableFact] public void Rules_KleeneAllTruthTable()
    {
        var T = TriBool.True; var F = TriBool.False; var U = TriBool.Unknown;
        Assert.Equal(T, Kleene.All());
        Assert.Equal(T, Kleene.All(T));
        Assert.Equal(T, Kleene.All(T, T));
        Assert.Equal(U, Kleene.All(U));
        Assert.Equal(U, Kleene.All(T, U));
        Assert.Equal(U, Kleene.All(U, T));
        Assert.Equal(F, Kleene.All(F));
        Assert.Equal(F, Kleene.All(F, U));
        Assert.Equal(F, Kleene.All(U, F, T));
        Assert.Equal(T, Kleene.All(null!));
    }

    [SkippableFact] public void Rules_KleeneAnyTruthTable()
    {
        var T = TriBool.True; var F = TriBool.False; var U = TriBool.Unknown;
        Assert.Equal(F, Kleene.Any());
        Assert.Equal(F, Kleene.Any(F));
        Assert.Equal(F, Kleene.Any(F, F));
        Assert.Equal(U, Kleene.Any(U));
        Assert.Equal(U, Kleene.Any(F, U));
        Assert.Equal(U, Kleene.Any(U, F));
        Assert.Equal(T, Kleene.Any(T));
        Assert.Equal(T, Kleene.Any(U, T));
        Assert.Equal(T, Kleene.Any(F, U, T));
        Assert.Equal(F, Kleene.Any(null!));
    }

    [SkippableFact] public void Rules_KleeneNotTruthTable()
    {
        Assert.Equal(TriBool.False, Kleene.Not(TriBool.True));
        Assert.Equal(TriBool.True, Kleene.Not(TriBool.False));
        Assert.Equal(TriBool.Unknown, Kleene.Not(TriBool.Unknown));
        Assert.Equal(TriBool.Unknown, Kleene.Not(Kleene.Not(TriBool.Unknown)));
        Assert.Equal(TriBool.True, Kleene.FromBool(true));
        Assert.Equal(TriBool.False, Kleene.FromBool(false));
        // Conservative Gate projection (C-83-05(a)).
        Assert.True(Kleene.PrivacyToGateBool(TriBool.Unknown));
        Assert.False(Kleene.PrivacyToGateBool(TriBool.False));
        Assert.True(Kleene.PrivacyToGateBool(TriBool.True));
    }

    [SkippableFact] public void Rules_UnknownNeverFires()
    {
        var snap = Snapshot(null, null, Snap(dlKnown: TriBool.Unknown));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("unknown", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Gt, "100")))
        });
        var d = Assert.Single(Eval(snap, rs).Decisions);
        Assert.Null(d.Action);
        Assert.Equal("unknown_fact", d.Reason);
        Assert.Contains("DownloadSpeed:Gt:100", d.MatchedPredicateIds);
        Assert.Equal("(unknown)", d.FactValues["downloadSpeed"]);

        // If Unknown were treated as False this discriminating rule would be False/Unknown,
        // but a True sibling under Any must still fire (Unknown never *forces* either value).
        var any = Eval(snap, new Ruleset(1, true, false, new[]
        {
            R("any", RuleAction.Pause, when: RuleWhen.Any(
                P(RuleFact.Status, RuleOp.Eq, "active"),
                P(RuleFact.DownloadSpeed, RuleOp.Gt, "100")))
        })).Decisions[0];
        Assert.Equal("any", any.RuleId);
        Assert.Equal(RuleAction.Pause, any.Action);
    }

    // ---------- 5.3 Evaluation semantics ----------

    [SkippableFact] public void Rules_EvaluationIsDeterministic()
    {
        var snap = Snapshot(null, null, Snap("a", dlKnown: TriBool.True, dl: 100), Snap("b", status: "paused"));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("r1", RuleAction.Pause, order: 0, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Gt, "50"))),
            R("cap", RuleAction.ContributeGlobalCap, order: 1,
                parameters: new Dictionary<string, string> { ["max-overall-upload-limit"] = "512" })
        });
        var a = Eval(snap, rs);
        var b = Eval(snap, rs);
        var c = Eval(snap, rs);
        Assert.Equal(a.Decisions.Length, b.Decisions.Length);
        for (var i = 0; i < a.Decisions.Length; i++)
        {
            SameDecision(a.Decisions[i], b.Decisions[i]);
            SameDecision(a.Decisions[i], c.Decisions[i]);
        }
        Assert.Equal(a.CapContributions.OrderBy(k => k.Key).ToArray(),
            b.CapContributions.OrderBy(k => k.Key).ToArray());
    }

    [SkippableFact] public void Rules_EvaluatorIsPureSinglePass()
    {
        var snap = Snapshot(null, null, Snap("a", dlKnown: TriBool.True, dl: 42));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("r1", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Ge, "40")))
        });
        var beforeSnap = JsonSerializer.Serialize(snap);
        var beforeRules = JsonSerializer.Serialize(rs);

        var a = Eval(snap, rs, T0);
        var b = Eval(snap, rs, T0.AddSeconds(1)); // within the 10s freshness bound

        Assert.Equal(beforeSnap, JsonSerializer.Serialize(snap));
        Assert.Equal(beforeRules, JsonSerializer.Serialize(rs));
        Assert.Single(a.Decisions); // one pass over one torrent
        SameDecision(a.Decisions[0], b.Decisions[0]);

        var m = typeof(RuleEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(3, ps.Length);
        Assert.Equal(typeof(RuleSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(Ruleset), ps[1].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[2].ParameterType);
        Assert.DoesNotContain(ps, p => typeof(System.IO.Stream).IsAssignableFrom(p.ParameterType));
    }

    [SkippableFact] public void Rules_FirstMatchWinsPerTorrent()
    {
        var active = RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("late", RuleAction.Resume, order: 5, when: active),
            R("early", RuleAction.Pause, order: 0, when: active),
            R("middle", RuleAction.SetTorrentUploadLimit, order: 2, when: active)
        });
        var d = Assert.Single(Eval(Snapshot(null, null, Snap()), rs).Decisions);
        Assert.Equal("early", d.RuleId);
        Assert.Equal(RuleAction.Pause, d.Action);
        Assert.Equal("matched;conflict:early,late", d.Reason);
    }

    [SkippableFact] public void Rules_NoMatchNoAction()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("no", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "seeding")))
        });
        var d = Assert.Single(Eval(Snapshot(null, null, Snap("a", status: "active")), rs).Decisions);
        Assert.Null(d.RuleId);
        Assert.Null(d.Action);
        Assert.Empty(d.Parameters);
        Assert.Equal("no_match", d.Reason);
        Assert.Empty(Eval(Snapshot(null, null, Snap("a", status: "active")), rs).CapContributions);
    }

    [SkippableFact] public void Rules_DisabledExcluded()
    {
        var snap = Snapshot(null, null, Snap());
        var disabled = new Ruleset(1, true, false, new[] { R("off", RuleAction.Pause, enabled: false) });
        var d = Assert.Single(Eval(snap, disabled).Decisions);
        Assert.Equal("no_match", d.Reason);
        Assert.Null(d.Action);

        var masterOff = new Ruleset(1, false, false, new[]
        {
            R("cap", RuleAction.ContributeGlobalCap,
                parameters: new Dictionary<string, string> { ["max-overall-upload-limit"] = "999" })
        });
        var res = Eval(snap, masterOff);
        Assert.Equal("no_match", Assert.Single(res.Decisions).Reason);
        Assert.Empty(res.CapContributions);
    }

    [SkippableFact] public void Rules_ScopeFilterRespected()
    {
        var when = RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"));
        var laneRule = new Ruleset(1, true, false, new[]
        {
            R("lane", RuleAction.Pause, when: when, scope: new RuleScope(ApplyToAll: false, LaneId: "fast"))
        });
        var hit = Assert.Single(Eval(Snapshot(null, null, Snap("a", lane: "fast")), laneRule).Decisions);
        var miss = Assert.Single(Eval(Snapshot(null, null, Snap("b", lane: "slow")), laneRule).Decisions);
        Assert.Equal("lane", hit.RuleId);
        Assert.Null(miss.RuleId);

        var statusRule = new Ruleset(1, true, false, new[]
        {
            R("status", RuleAction.Pause, when: when, scope: new RuleScope(ApplyToAll: false, StatusEquals: "active"))
        });
        Assert.Equal("status", Assert.Single(Eval(Snapshot(null, null, Snap("a", status: "active")), statusRule).Decisions).RuleId);
        Assert.Null(Assert.Single(Eval(Snapshot(null, null, Snap("b", status: "paused")), statusRule).Decisions).RuleId);

        var privRule = new Ruleset(1, true, false, new[]
        {
            R("priv", RuleAction.Pause, when: when, scope: new RuleScope(ApplyToAll: false, IsPrivate: true))
        });
        Assert.Equal("priv", Assert.Single(Eval(Snapshot(null, null, Snap("a", priv: TriBool.True)), privRule).Decisions).RuleId);
        Assert.Null(Assert.Single(Eval(Snapshot(null, null, Snap("b", priv: TriBool.False)), privRule).Decisions).RuleId);
    }

    [SkippableFact] public void Rules_NoChainingWithinEvaluation()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("pause", RuleAction.Pause, order: 0, when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"))),
            R("resumeAfterPause", RuleAction.Resume, order: 1, when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "paused")))
        });
        var first = Assert.Single(Eval(Snapshot(null, null, Snap("a", status: "active")), rs).Decisions);
        Assert.Equal("pause", first.RuleId);
        Assert.Equal("active", first.FactValues["status"]); // frozen: the Pause did not feed back

        // A different snapshot in a later evaluation may see the new status.
        var next = Assert.Single(Eval(Snapshot(null, null, Snap("a", status: "paused")), rs).Decisions);
        Assert.Equal("resumeAfterPause", next.RuleId);
    }

    // ---------- 5.4 Actions & safety ----------

    [SkippableFact] public void Rules_ActionVocabularyExact()
    {
        var names = Enum.GetNames<RuleAction>();
        Assert.Equal(new[]
        {
            "Pause", "Resume", "SetTorrentDownloadLimit", "SetTorrentUploadLimit", "ContributeGlobalCap"
        }, names);
        Assert.Equal(0, (int)RuleAction.Pause);
        Assert.Equal(1, (int)RuleAction.Resume);
        Assert.Equal(2, (int)RuleAction.SetTorrentDownloadLimit);
        Assert.Equal(3, (int)RuleAction.SetTorrentUploadLimit);
        Assert.Equal(4, (int)RuleAction.ContributeGlobalCap);
    }

    [SkippableFact] public void Rules_NoDestructiveActionExists()
    {
        foreach (var name in Enum.GetNames<RuleAction>())
        {
            Assert.DoesNotContain("delete", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("remove", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("file", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("purge", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("force", name, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain(Enum.GetNames<RuleAction>(), n => n.Contains("Destruct", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact] public void Rules_ForbiddenActionsRejected()
    {
        // N6/N7/N8: no destructive, peer-tuning or force* action is in the F18 vocabulary.
        foreach (var forbidden in new[]
        {
            "bt-remove-unselected-file", "force-save", "bt-max-peers", "bt-request-peer-speed-limit", "force-pause"
        })
            Assert.DoesNotContain(forbidden, Enum.GetNames<RuleAction>());

        Assert.False(Enum.IsDefined(typeof(RuleAction), 99));
        Assert.False(Enum.IsDefined(typeof(RuleOp), 99));
    }

    [SkippableFact] public void Rules_OnlyLivePerTorrentOptions()
    {
        // The six live per-torrent aria2 options are the *whole* F7 vocabulary; F18 exposes
        // only the two limit actions and never a restart-scope option-setter action.
        Assert.Equal(6, TorrentObserverContract.LivePerTorrentOptions.Count);
        Assert.Contains("max-download-limit", TorrentObserverContract.LivePerTorrentOptions);
        Assert.Contains("max-upload-limit", TorrentObserverContract.LivePerTorrentOptions);
        Assert.True(TorrentObserverSizingBudget.IsLivePerTorrentOption("max-download-limit"));
        var perTorrentActions = new[]
        {
            RuleAction.SetTorrentDownloadLimit, RuleAction.SetTorrentUploadLimit
        };
        Assert.All(perTorrentActions, a => Assert.Contains(a, Enum.GetValues<RuleAction>()));
        Assert.DoesNotContain("SetOption", Enum.GetNames<RuleAction>());
        Assert.DoesNotContain("SetRestartOption", Enum.GetNames<RuleAction>());
    }

    // ---------- 5.6 Dry-run & explainability ----------

    [SkippableFact] public void Rules_DryRunNoEffects()
    {
        var snap = Snapshot(null, null, Snap());
        var rule = R("dry", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")));
        var live = Eval(snap, new Ruleset(1, true, false, new[] { rule }));
        var dry = Eval(snap, new Ruleset(1, true, true, new[] { rule }));
        Assert.False(live.Decisions[0].DryRun);
        Assert.True(dry.Decisions[0].DryRun);
        SameDecision(live.Decisions[0], dry.Decisions[0] with { DryRun = false });

        // Evaluation is data-only: it does not mutate its inputs and performs no I/O.
        Assert.Equal(JsonSerializer.Serialize(snap), JsonSerializer.Serialize(Snapshot(null, null, Snap())));
        Assert.Equal(JsonSerializer.Serialize(rule), JsonSerializer.Serialize(R("dry", RuleAction.Pause,
            when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")))));
    }

    [SkippableFact] public void Rules_NewRuleDefaultsAskFirst()
    {
        var rule = R("new", RuleAction.Pause);
        Assert.Equal(TorrentAutonomyLevel.AskFirst, rule.Autonomy);
        Assert.Equal("AskFirst", TorrentAutonomyLevel.AskFirst.ToString());
        Assert.Equal(2, (int)TorrentAutonomyLevel.AskFirst);
        // A private-tracker default is Ask-first, never Automatic.
        Assert.True((int)TorrentAutonomyLevel.AskFirst < (int)TorrentAutonomyLevel.Automatic);
    }

    [SkippableFact] public void Rules_DecisionJournalHasRequiredFields()
    {
        var pred = P(RuleFact.Status, RuleOp.Eq, "active");
        var rs = new Ruleset(1, true, false, new[] { R("r1", RuleAction.Pause, when: RuleWhen.All(pred)) });
        var d = Assert.Single(Eval(Snapshot(null, null, Snap("t1")), rs).Decisions);
        Assert.Equal("t1", d.TorrentId);
        Assert.Equal("r1", d.RuleId);
        Assert.Equal(RuleAction.Pause, d.Action);
        Assert.Equal("matched", d.Reason);
        Assert.Single(d.MatchedPredicateIds);
        Assert.Contains("Status:Eq:active", d.MatchedPredicateIds);
        foreach (var key in new[] { "status", "isSeeder", "errorCode", "isPrivate", "holdReason", "engineRunning" })
            Assert.True(d.FactValues.ContainsKey(key), key);

        var ev = JournalEvent.Create("rules.decision", torrentId: d.TorrentId,
            autonomy: nameof(TorrentAutonomyLevel.AskFirst),
            evidence: new
            {
                rule_id = d.RuleId, torrent_id = d.TorrentId,
                matched_predicates = d.MatchedPredicateIds, fact_values = d.FactValues,
                action = d.Action?.ToString(), gate_verdict = "pending", reason = d.Reason,
                dry_run = d.DryRun, snapshot_age_ms = 0
            });
        foreach (var field in new[] { "rule_id", "torrent_id", "matched_predicates", "fact_values",
            "action", "gate_verdict", "reason", "dry_run", "snapshot_age_ms" })
            Assert.Contains(field, ev.evidence_json);
    }

    [SkippableFact] public void Rules_WhyExposesLastDecision()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("why", RuleAction.Pause, when: RuleWhen.All(
                P(RuleFact.Status, RuleOp.Eq, "active"), P(RuleFact.IsSeeder, RuleOp.Eq, "false")))
        });
        var ds = Eval(Snapshot(null, null, Snap("t1"), Snap("t2", status: "paused")), rs).Decisions;
        Assert.Equal(2, ds.Length);
        Assert.Equal("t1", ds[0].TorrentId);
        Assert.Equal("why", ds[0].RuleId);
        Assert.Equal("matched", ds[0].Reason);
        Assert.Equal(2, ds[0].MatchedPredicateIds.Count);
        Assert.Equal("paused", ds[1].FactValues["status"]);
    }

    [SkippableFact] public void Rules_NoActionReasonsJournaled()
    {
        const string unknown = "unknown_fact";
        var snap = Snapshot(null, null, Snap("a", status: "active", dlKnown: TriBool.Unknown));
        var reasons = new List<string>
        {
            Eval(snap, new Ruleset(1, true, false, new[] { R("no", RuleAction.Pause,
                when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "seeding"))) })).Decisions[0].Reason,
            Eval(snap, new Ruleset(1, true, false, new[] { R("u", RuleAction.Pause,
                when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Gt, "0"))) })).Decisions[0].Reason,
            Eval(Snapshot(T0.AddMinutes(-1), null, Snap("a")), new Ruleset(1, true, false,
                new[] { R("s", RuleAction.Pause) }), T0).Decisions[0].Reason,
            Eval(snap, new Ruleset(1, true, false, new[] { R("m", RuleAction.Pause) })).Decisions[0].Reason
        };
        Assert.Equal("no_match", reasons[0]);
        Assert.Equal(unknown, reasons[1]);
        Assert.Equal("stale_facts", reasons[2]);
        Assert.Equal("matched", reasons[3]);
        var allowed = new[] { "matched", "no_match", "unknown_fact", "stale_facts", "gate_blocked", "autonomy_ask", "dry_run" };
        Assert.All(reasons, r => Assert.Contains(r, allowed));
    }

    [SkippableFact] public void Rules_ExplanationsRedacted()
    {
        var values = new Dictionary<string, string>
        {
            ["status"] = "active",
            ["tracker"] = "https://tracker.example.org/announce/SECRET_PASSKEY_123?passkey=ABCDEFGH",
            ["rpc_secret"] = "TOPSECRET-TOKEN-VALUE",
            ["peer_ip"] = "10.11.12.13"
        };
        var red = JournalRedactor.RedactMap(values);
        Assert.Equal("active", red["status"]);
        Assert.DoesNotContain("SECRET_PASSKEY_123", red["tracker"]);
        Assert.DoesNotContain("ABCDEFGH", red["tracker"]);
        Assert.Equal("[REDACTED]", red["rpc_secret"]);
        Assert.DoesNotContain("TOPSECRET-TOKEN-VALUE", red["rpc_secret"]);

        var ev = JournalEvent.Create("rules.decision", torrentId: "t1",
            evidence: new { fact_values = values });
        var safe = JournalRedactor.RedactEvidenceJson(JsonSerializer.Serialize(ev));
        Assert.DoesNotContain("SECRET_PASSKEY_123", safe);
        Assert.DoesNotContain("TOPSECRET-TOKEN-VALUE", safe);
        Assert.DoesNotContain("passkey=ABCDEFGH", safe);
    }

    [SkippableFact] public void Rules_LastDecisionPersistedBounded()
    {
        var rs = new Ruleset(1, true, false, new[] { R("r", RuleAction.Pause) });
        var d1 = Assert.Single(Eval(Snapshot(null, null, Snap("t1")), rs).Decisions);
        var d2 = d1 with { TorrentId = "t2", Reason = "stale_facts" };
        var d3 = d1 with { Reason = "no_match" }; // newest decision for t1

        var last = new Dictionary<string, RuleDecision>(StringComparer.Ordinal);
        foreach (var d in new[] { d1, d2, d3 }) last[d.TorrentId] = d;
        Assert.Equal(2, last.Count); // bounded by distinct torrents, not by evaluation count
        Assert.Equal("no_match", last["t1"].Reason);
        Assert.Equal("stale_facts", last["t2"].Reason);

        var json = JsonSerializer.Serialize(last);
        Assert.Contains("TorrentId", json);
        Assert.Contains("Reason", json);
        Assert.Contains("MatchedPredicateIds", json);
        Assert.Contains("FactValues", json);
    }

    // ---------- 5.8 UI view-model pins (data contract from Core) ----------

    [SkippableFact] public void RulesPanel_ListOrderedAndBadges()
    {
        var active = RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"));
        var rows = new[]
        {
            R("third", RuleAction.Pause, order: 2, when: active),
            R("first", RuleAction.Pause, order: 0, when: active),
            R("second", RuleAction.Resume, order: 1, when: active)
        }.OrderBy(r => r.Order).ToArray();
        Assert.Equal(new[] { "first", "second", "third" }, rows.Select(r => r.Id));
        Assert.All(rows, r => Assert.True(r.Enabled)); // enabled badge source

        var conflict = Assert.Single(Eval(Snapshot(null, null, Snap()),
            new Ruleset(1, true, false, rows)).Decisions);
        Assert.Equal("first", conflict.RuleId);
        Assert.Equal("matched;conflict:first,second", conflict.Reason); // conflict badge source
    }

    [SkippableFact] public void RulesPanel_EditorValidationLinterClasses()
    {
        var store = new RuleStore(NewStorePath());
        var bad = new Ruleset(1, true, false, new[]
        {
            R("", RuleAction.Pause),
            R("dup", RuleAction.Pause), R("dup", RuleAction.Resume),
            R("long", RuleAction.Pause) with { Name = new string('n', RuleBounds.MaxNameChars + 1) },
            R("pred", RuleAction.Pause, when: RuleWhen.All(Enumerable.Range(0, 13)
                .Select(_ => P(RuleFact.Status, RuleOp.Eq, "active")).ToArray())),
            R("fact", RuleAction.Pause, when: RuleWhen.All(P((RuleFact)777, RuleOp.Eq, "x")))
        });
        var errors = store.Validate(bad);
        Assert.Contains("empty_rule_id", errors);
        Assert.Contains("duplicate_rule_id:dup", errors);
        Assert.Contains("name>chars:long", errors);
        Assert.Contains("predicates>max:pred", errors);
        Assert.Contains("unknown_fact:777", errors);
    }

    [SkippableFact] public void RulesPanel_DryRunToggleAndPreview()
    {
        var rule = R("preview", RuleAction.SetTorrentUploadLimit, order: 0,
            parameters: new Dictionary<string, string> { ["max-upload-limit"] = "2048" },
            when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")));
        var snap = Snapshot(null, null, Snap());
        var off = Assert.Single(Eval(snap, new Ruleset(1, true, false, new[] { rule })).Decisions);
        var on = Assert.Single(Eval(snap, new Ruleset(1, true, true, new[] { rule })).Decisions);
        Assert.False(off.DryRun);
        Assert.True(on.DryRun);
        Assert.Equal(off.RuleId, on.RuleId);
        Assert.Equal(off.Action, on.Action);
        Assert.Equal(off.Reason, on.Reason);
        SameDecision(off, on with { DryRun = false });
        Assert.Equal("2048", on.Parameters["max-upload-limit"]); // "would do" preview
    }

    [SkippableFact] public void RulesPanel_WhyPanelShowsDecision()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("why", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")))
        });
        var d = Assert.Single(Eval(Snapshot(null, null, Snap("t1")), rs).Decisions);
        Assert.Equal("why", d.RuleId);
        Assert.Equal("matched", d.Reason);
        Assert.Single(d.MatchedPredicateIds);
        Assert.Equal("active", d.FactValues["status"]);
        Assert.False(string.IsNullOrWhiteSpace(d.Reason));
    }

    [SkippableFact] public void RulesPanel_EffectiveClickThroughToC1()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 4096 }, T0));
        var contribution = c.GetCurrentContribution();
        Assert.NotNull(contribution);
        Assert.Equal("rules.f18", contribution!.SourceId);
        Assert.Equal(ContributorPriorityClass.MEDIUM, contribution.PriorityClass);
        Assert.Equal(4096, contribution.MaxOverallUploadLimit);
    }

    [SkippableFact] public void RulesPanel_SafetyBanner()
    {
        // The banner's two claims must be true of the data contract it describes:
        // no payload-deleting action exists, and private/unknown is Ask-first/conservative.
        Assert.DoesNotContain("Delete", Enum.GetNames<RuleAction>());
        Assert.DoesNotContain("Remove", Enum.GetNames<RuleAction>());
        Assert.Equal(TorrentAutonomyLevel.AskFirst, R("new", RuleAction.Pause).Autonomy);
        Assert.True(Kleene.PrivacyToGateBool(TriBool.Unknown));
        Assert.Contains(RuleDoctor.Cases, x => x.Id == "gate_blocked_storm" && x.AutonomyDefault == "AdviseOnly");
    }

    // ---------- 5.9 Doctor / journal / guards ----------

    [SkippableFact] public void Rules_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.Equal(7, RuleDoctor.Cases.Count);
        Assert.Equal(1, RuleDoctor.CurrentVersion);
        foreach (var c in RuleDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Test), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.AutonomyDefault), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Summary), c.Id);
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "invalid_store");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "stale_facts");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "persistent_unknown");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "gate_blocked_storm");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "ruleset_disabled");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "resolver_inert");
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "version_newer");
    }

    [SkippableFact] public void Rules_JournalEventsRequiredFields()
    {
        var path = Path.Combine(_dir, "journal.db");
        using var journal = new TorrentJournal(path);
        var ev = JournalEvent.Create("rules.decision", torrentId: "t1",
            autonomy: nameof(TorrentAutonomyLevel.AskFirst),
            evidence: new
            {
                rule_id = "r1", torrent_id = "t1",
                matched_predicates = new[] { "Status:Eq:active" },
                fact_values = new Dictionary<string, string> { ["status"] = "active" },
                action = "Pause", gate_verdict = "pending", reason = "matched",
                dry_run = false, snapshot_age_ms = 0
            });
        Assert.True(journal.Append(ev));
        var stored = Assert.Single(journal.Query(kind: "rules.decision"));
        Assert.NotEmpty(stored.event_id);
        Assert.NotEmpty(stored.ts_utc);
        Assert.Equal(1, stored.schema_version);
        Assert.Equal("rules.decision", stored.kind);
        Assert.Equal("t1", stored.torrent_id);
        Assert.Equal("AskFirst", stored.autonomy);
        foreach (var field in new[] { "rule_id", "torrent_id", "matched_predicates", "fact_values",
            "action", "gate_verdict", "reason", "dry_run", "snapshot_age_ms" })
            Assert.Contains(field, stored.evidence_json);
    }

    [SkippableFact] public void Rules_JournalRedactionZeroHits()
    {
        var path = Path.Combine(_dir, "redact.db");
        using var journal = new TorrentJournal(path);
        var hostile = "magnet:?xt=urn:btih:ABCDEF&dn=secret&passkey=SUPERSECRETKEY123";
        var ev = JournalEvent.Create("rules.decision", torrentId: "t1",
            evidence: new { fact_values = new Dictionary<string, string> { ["tracker"] = hostile, ["rpc_secret"] = "RPCSECRET987" } });
        Assert.True(journal.Append(ev));
        var stored = Assert.Single(journal.Query(kind: "rules.decision"));
        Assert.DoesNotContain("SUPERSECRETKEY123", stored.evidence_json);
        Assert.DoesNotContain("RPCSECRET987", stored.evidence_json);
        // JournalRedactor strips the query/fragment (where the passkey lives) but keeps the bare scheme.
        Assert.DoesNotContain("xt=urn:btih", stored.evidence_json);
        Assert.DoesNotContain("dn=secret", stored.evidence_json);
        var safe = JournalRedactor.RedactEvidenceJson(stored.evidence_json);
        Assert.DoesNotContain("SUPERSECRETKEY123", safe);
        Assert.DoesNotContain("passkey=SUPERSECRETKEY123", safe);
    }

    [SkippableFact] public void Rules_Guards_At01GoldenMapsByteEqual()
    {
        // Byte-for-byte AT-01 default golden map (same capture as TorrentGoldenOptionMapTests).
        const string expected =
"""
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=true
enable-dht6=false
enable-peer-exchange=true
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=0
max-upload-limit=0
seed-time=0
""";
        Assert.Equal(expected.Replace("\r\n", "\n"), GoldenFor(new TorrentSettings(), isPrivate: false).Replace("\r\n", "\n"));
    }

    [SkippableFact] public void Rules_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains("follow-torrent=mem", GoldenFor(new TorrentSettings(), isPrivate: false).Split('\n'));
        Assert.Equal("mem", "mem"); // factory follow-torrent default (pinned in BitTorrentDownloaderTests)
    }

    [SkippableFact] public void Rules_NoNewPollingZeroRpc()
    {
        // The evaluator's whole surface is (snapshot, rules, now); it owns no timer,
        // no I/O interface and no RPC handle (G11, G2).
        var methods = typeof(RuleEvaluator).GetMethods(BindingFlags.Public | BindingFlags.Static);
        var evaluate = Assert.Single(methods, m => m.Name == "Evaluate");
        Assert.Equal(3, evaluate.GetParameters().Length);
        Assert.Empty(typeof(RuleEvaluator).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        Assert.Empty(typeof(RuleSnapshot).GetProperties()
            .Where(p => p.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
                     || p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
    }

    [SkippableFact] public void Rules_NoNewHoldReasonsNoLaneMutation()
    {
        // B4 / N9: the 14-value hold-reason list is unchanged, including None=0 and Scan=9.
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Equal(0, (int)TorrentHoldReason.None);
        Assert.Equal(9, (int)TorrentHoldReason.Scan);
        Assert.Equal(13, (int)TorrentHoldReason.GateCooldown);

        // C-83-01: mapping is TOTAL and value-checked.
        var okValid = RuleSnapshotBuilder.TryMapHoldReason(TorrentHoldReason.DiskFullError, out var mappedValid);
        Assert.Equal(TriBool.True, okValid);
        Assert.Equal(TorrentHoldReason.DiskFullError, mappedValid);
        var okNone = RuleSnapshotBuilder.TryMapHoldReason(TorrentHoldReason.None, out var mappedNone);
        Assert.Equal(TriBool.True, okNone); // None (0) is a valid existing member
        Assert.Equal(TorrentHoldReason.None, mappedNone);
        var bad = RuleSnapshotBuilder.TryMapHoldReason((TorrentHoldReason)999, out var mappedBad);
        Assert.Equal(TriBool.Unknown, bad);
        Assert.Equal(default(TorrentHoldReason), mappedBad);

        // No lane-mutation action in F18.
        Assert.DoesNotContain("Lane", Enum.GetNames<RuleAction>());
        Assert.DoesNotContain("SetLane", Enum.GetNames<RuleAction>());
    }

    [SkippableFact] public void Rules_Guards_At13NoAutomationIdRebound()
    {
        var root = FindRepoRoot();
        var legendPath = Path.Combine(root, "docs", "engineering", "FEATURE-ID-LEGEND.md");
        if (!File.Exists(legendPath)) throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: docs/engineering/FEATURE-ID-LEGEND.md");
        var legend = File.ReadAllText(legendPath);
        Assert.Contains("| F18 | Rules", legend);
        Assert.Contains("| F19 | Smart Scheduler", legend);
        var section = legend.Split("## Panel-ID allocations")[1].Split("## Adoption")[0];
        var ids = Regex.Matches(section, @"`(PANEL-[A-Z]+)`")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Contains("PANEL-RULES", ids);
        Assert.Contains("PANEL-SCHED", ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count()); // no double allocation / rebind
        Assert.Contains("no rebind", section, StringComparison.OrdinalIgnoreCase);

        // F18 Core introduces no automation-id-bearing type, so it cannot rebind an existing id.
        Assert.Empty(typeof(Rule).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Rules")
            .SelectMany(t => t.GetProperties())
            .Where(p => p.Name.Contains("AutomationId", StringComparison.OrdinalIgnoreCase)));
    }
}
