using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;

namespace Gannet.Core.Tests.Rules;

// TASK 0.83 (F18 / SLICE 4): pure Core tests for the production rules driver
// contracts and RulesJournalKinds.
public sealed class Task083DriverTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task083DriverTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-driver-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static RulePredicate P(RuleFact fact, RuleOp op, string value) => new(fact, op, value);

    private static Rule R(
        string id,
        RuleAction action,
        int order = 0,
        RuleWhen? when = null,
        IReadOnlyDictionary<string, string>? parameters = null,
        bool enabled = true)
        => new(id, id, enabled, order, new RuleScope(),
            when ?? RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")),
            new RuleThen(action, parameters ?? new Dictionary<string, string>()));

    private static TorrentFactSnapshot Snap(
        string id = "t1",
        string? status = "active",
        TriBool seeder = TriBool.Unknown,
        TriBool dlKnown = TriBool.Unknown, long dl = 0,
        TriBool errKnown = TriBool.Unknown, int err = 0,
        TriBool isPrivate = TriBool.Unknown,
        TriBool hrKnown = TriBool.Unknown, TorrentHoldReason hr = default)
        => new(
            id, status, null, seeder,
            dlKnown, dl,
            TriBool.Unknown, 0,
            TriBool.Unknown, 0,
            TriBool.Unknown, 0,
            TriBool.Unknown, 0,
            TriBool.Unknown, 0,
            errKnown, err,
            isPrivate, null, hrKnown, hr,
            T0, T0, T0, T0, T0);

    private static RuleSnapshot Snapshot(params TorrentFactSnapshot[] torrents)
        => new(torrents.ToImmutableArray(),
            new EnvironmentFactSnapshot(torrents.Length, 0, 0, TriBool.True),
            T0, RuleSnapshotBuilder.DefaultMaxFactAge);

    [Fact]
    public void RulesJournalKinds_ListsThreeNewAndExistingKinds()
    {
        foreach (var expected in new[]
        {
            "rules.evaluation",
            "rules.triggered",
            "rules.cleared",
            "rules.decision",
            "rules.flag_changed",
            "rules.gate_decision",
            "rules.gate_blocked",
            "rules.action_applied",
            "rules.dryrun_decision",
            "rules.invalid_store"
        })
        {
            Assert.Contains(expected, RulesJournalKinds.All);
            Assert.True(RulesJournalKinds.IsRulesKind(expected));
        }

        Assert.False(RulesJournalKinds.IsRulesKind("unknown.kind"));
    }

    [Fact]
    public void Task083_SnapshotBuilder_MapsMissingValuesToUnknown()
    {
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.PrivacyFromInfoDict(false, false, false));
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.PrivacyFromInfoDict(false, true, true));
        Assert.Equal(TriBool.False, RuleSnapshotBuilder.PrivacyFromInfoDict(true, false, false));
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.PrivacyFromInfoDict(true, true, true));

        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.ErrorCodeAvailability(null));
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.ErrorCodeAvailability("active"));
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.ErrorCodeAvailability("waiting"));
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.ErrorCodeAvailability("error"));
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.ErrorCodeAvailability("paused"));

        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.TryMapHoldReason((TorrentHoldReason)999, out _));
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.TryMapHoldReason(TorrentHoldReason.None, out var mapped));
        Assert.Equal(TorrentHoldReason.None, mapped);

        var ruleset = new Ruleset(1, true, false, new[]
        {
            R("err", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.ErrorCode, RuleOp.Eq, "0"))),
            R("priv", RuleAction.Pause, order: 1, when: RuleWhen.All(P(RuleFact.IsPrivate, RuleOp.Eq, "false")))
        });
        var snap = Snapshot(Snap("t1", status: "active", errKnown: TriBool.Unknown, isPrivate: TriBool.Unknown));
        var decision = Assert.Single(RuleEvaluator.Evaluate(snap, ruleset, T0).Decisions);
        Assert.Null(decision.RuleId);
        Assert.Null(decision.Action);
        Assert.Equal("unknown_fact", decision.Reason);
    }

    [Fact]
    public void Task083_FiveSecondSettle_SuppressesEarlyEvaluation()
    {
        var now = T0;
        var debouncer = new Debouncer(() => now);
        Assert.Equal(TimeSpan.FromSeconds(5), Debouncer.StabilityWindow);

        Assert.False(debouncer.ShouldEmitAfterStability("rules.eval", 1));
        now = T0.AddSeconds(2);
        Assert.False(debouncer.ShouldEmitAfterStability("rules.eval", 1));
        now = T0.AddSeconds(4);
        Assert.False(debouncer.ShouldEmitAfterStability("rules.eval", 1));
        now = T0.AddSeconds(5);
        Assert.True(debouncer.ShouldEmitAfterStability("rules.eval", 1));
    }

    [Fact]
    public void Task083_EdgeTriggeredJournal_TriggeredOnceOnEdgeAndClearedOnceOnRelease()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "edge.db"));
        var ruleset = new Ruleset(1, true, false, new[]
        {
            R("slow", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Lt, "100")))
        });
        var lastRule = new Dictionary<string, string>(StringComparer.Ordinal);

        void Step(TorrentFactSnapshot t)
        {
            var res = RuleEvaluator.Evaluate(Snapshot(t), ruleset, T0);
            foreach (var d in res.Decisions)
            {
                lastRule.TryGetValue(d.TorrentId, out var prev);
                if (prev is null && d.RuleId is not null)
                {
                    lastRule[d.TorrentId] = d.RuleId;
                    journal.Append(JournalEvent.Create("rules.triggered", torrentId: d.TorrentId,
                        evidence: new { torrent = d.TorrentId, rule = d.RuleId }));
                }
                else if (prev is not null && d.RuleId is null)
                {
                    lastRule.Remove(d.TorrentId);
                    journal.Append(JournalEvent.Create("rules.cleared", torrentId: d.TorrentId,
                        evidence: new { torrent = d.TorrentId, previous_rule = prev }));
                }
            }
        }

        Step(Snap("t1", dlKnown: TriBool.True, dl: 10));
        Step(Snap("t1", dlKnown: TriBool.True, dl: 20));
        Assert.Single(journal.Query(kind: "rules.triggered"));
        Assert.Empty(journal.Query(kind: "rules.cleared"));

        Step(Snap("t1", dlKnown: TriBool.True, dl: 500));
        Step(Snap("t1", dlKnown: TriBool.True, dl: 600));
        Assert.Single(journal.Query(kind: "rules.triggered"));
        Assert.Single(journal.Query(kind: "rules.cleared"));
    }

    [Fact]
    public void Task083_ContributeGlobalCap_ProducesC1ContributionNotEngineCall()
    {
        var ruleset = new Ruleset(1, true, false, new[]
        {
            R("cap", RuleAction.ContributeGlobalCap,
                parameters: new Dictionary<string, string> { ["max-overall-upload-limit"] = "65536" })
        });

        var result = RuleEvaluator.Evaluate(Snapshot(Snap("t1")), ruleset, T0);
        Assert.Equal(65536L, result.CapContributions["max-overall-upload-limit"]);

        var resolver = new CapResolver();
        var contributor = new RulesContributor();
        contributor.SetRegistered(true);
        resolver.Register(contributor);

        Assert.True(contributor.Publish(result.CapContributions, T0, "rules"));
        var effective = resolver.GetEffectiveCaps(T0);
        Assert.Equal(65536L, effective.MaxOverallUploadLimit.Value);
        Assert.Contains(RulesContributor.SourceIdValue, effective.MaxOverallUploadLimit.BindingSources);

        var memberNames = typeof(RulesContributor)
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name);
        Assert.DoesNotContain(memberNames, n => n.Contains("Engine", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Task083_DisabledOrDryRun_ProducesNoContributionAndNoAction()
    {
        Assert.False(RulesFeatureFlags.UseRules);

        var disabledRuleset = new Ruleset(1, MasterEnabled: false, DryRun: false, new[]
        {
            R("pause", RuleAction.Pause),
            R("cap", RuleAction.ContributeGlobalCap, order: 1,
                parameters: new Dictionary<string, string> { ["max-overall-upload-limit"] = "1024" })
        });
        var disabledEval = RuleEvaluator.Evaluate(Snapshot(Snap("t1")), disabledRuleset, T0);
        Assert.Empty(disabledEval.CapContributions);
        Assert.All(disabledEval.Decisions, d => Assert.Null(d.Action));

        var dryRunRuleset = new Ruleset(1, MasterEnabled: true, DryRun: true, new[]
        {
            R("pause", RuleAction.Pause),
            R("cap", RuleAction.ContributeGlobalCap, order: 1,
                parameters: new Dictionary<string, string> { ["max-overall-upload-limit"] = "1024" })
        });
        var dryEval = RuleEvaluator.Evaluate(Snapshot(Snap("t1")), dryRunRuleset, T0);
        Assert.Empty(dryEval.CapContributions);
        Assert.All(dryEval.Decisions, d => Assert.True(d.DryRun));
    }

    [Fact]
    public void Task083_RatioRule_FiresOnlyWhenRatioKnownTrue_AndUnknownNeverFires()
    {
        var ruleset = new Ruleset(1, true, false, new[]
        {
            R("r-ratio", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.Ratio, RuleOp.Ge, "1.5")))
        });

        var knownTorrent = Snap("t-known") with { RatioKnown = TriBool.True, Ratio = 2.0 };
        var knownDecision = Assert.Single(RuleEvaluator.Evaluate(Snapshot(knownTorrent), ruleset, T0).Decisions);
        Assert.Equal("r-ratio", knownDecision.RuleId);
        Assert.Equal(RuleAction.Pause, knownDecision.Action);
        Assert.Equal("matched", knownDecision.Reason);

        var unknownTorrent = Snap("t-unknown") with { RatioKnown = TriBool.Unknown, Ratio = 0.0 };
        var unknownDecision = Assert.Single(RuleEvaluator.Evaluate(Snapshot(unknownTorrent), ruleset, T0).Decisions);
        Assert.Null(unknownDecision.RuleId);
        Assert.Null(unknownDecision.Action);
        Assert.Equal("unknown_fact", unknownDecision.Reason);
    }

    [Fact]
    public void Task083_HoldReasonAndLane_StayUnknownAndNeverFireWhenAbsent()
    {
        var ruleset = new Ruleset(1, true, false, new[]
        {
            R("r-hold", RuleAction.Pause, order: 0,
                when: RuleWhen.All(P(RuleFact.HoldReason, RuleOp.Eq, nameof(TorrentHoldReason.None)))),
            R("r-lane", RuleAction.Pause, order: 1,
                when: RuleWhen.All(P(RuleFact.Lane, RuleOp.Eq, "bulk")))
        });

        var snap = Snapshot(Snap("t-absent", hrKnown: TriBool.Unknown));
        var decision = Assert.Single(RuleEvaluator.Evaluate(snap, ruleset, T0).Decisions);
        Assert.Null(decision.RuleId);
        Assert.Null(decision.Action);
        Assert.Equal("unknown_fact", decision.Reason);
    }
}
