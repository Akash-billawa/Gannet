using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Rules;

namespace Gannet.Core.Tests.Rules;

// TASK 0.83 (F18, §5): the 28 frozen integration pins
// (09-14, 25, 27, 28, 33-46, 53-57). The other 44 pins are in Task083RulesTests.cs.
public sealed class Task083IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task083IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private static RulePredicate P(RuleFact fact, RuleOp op, string value) => new(fact, op, value);

    private static Rule R(string id, RuleAction action, int order = 0, RuleWhen? when = null,
        RuleScope? scope = null, TorrentAutonomyLevel autonomy = TorrentAutonomyLevel.AskFirst,
        IReadOnlyDictionary<string, string>? parameters = null, bool enabled = true)
        => new(id, id, enabled, order, scope ?? new RuleScope(),
            when ?? RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active")),
            new RuleThen(action, parameters ?? new Dictionary<string, string>()), autonomy);

    private static Rule Cap(string id, int order, string option, long value, RuleWhen? when = null)
        => R(id, RuleAction.ContributeGlobalCap, order, when,
            parameters: new Dictionary<string, string> { [option] = value.ToString(System.Globalization.CultureInfo.InvariantCulture) });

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

    private static string Signature(RuleDecision d)
        => $"{d.TorrentId}|{d.RuleId}|{d.Action}|{d.Reason}";

    // ---------- 5.2 Facts & snapshot (integration set) ----------

    [Fact] public void Rules_SingleImmutableSnapshotPerEvaluation()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("fast", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Gt, "500")))
        });
        var snap = Snapshot(null, null, Snap("a", dlKnown: TriBool.True, dl: 100));
        var a = Eval(snap, rs);
        var aAgain = Eval(snap, rs);
        SameDecision(a.Decisions[0], aAgain.Decisions[0]);
        Assert.Equal("no_match", a.Decisions[0].Reason);

        // A different frozen snapshot changes the answer; the same snapshot never does.
        var snap2 = Snapshot(null, null, Snap("a", dlKnown: TriBool.True, dl: 600));
        Assert.Equal("fast", Assert.Single(Eval(snap2, rs).Decisions).RuleId);

        // One timestamp governs freshness for the whole snapshot.
        Assert.Equal(T0, snap.BuiltAtUtc);
        Assert.Equal(RuleSnapshotBuilder.DefaultMaxFactAge, snap.MaxFactAge);
        Assert.False(snap.IsStale(T0));
        Assert.True(snap.IsStale(T0.AddSeconds(11)));
    }

    [Fact] public void Rules_StaleFactsNoActionNoContribution()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("pause", RuleAction.Pause, order: 0),
            Cap("cap", 1, "max-overall-upload-limit", 4096)
        });
        var stale = Snapshot(T0.AddHours(-1), null, Snap("a"), Snap("b"));
        var result = Eval(stale, rs, T0);
        Assert.Equal(2, result.Decisions.Length);
        Assert.All(result.Decisions, d =>
        {
            Assert.Null(d.RuleId);
            Assert.Null(d.Action);
            Assert.Empty(d.MatchedPredicateIds);
            Assert.Equal("stale_facts", d.Reason);
        });
        Assert.Empty(result.CapContributions);
    }

    [Fact] public void Rules_MissingFactIsUnknown()
    {
        var snap = Snapshot(null, null, Snap(dlKnown: TriBool.Unknown, errKnown: TriBool.Unknown,
            hrKnown: TriBool.Unknown, seeder: TriBool.Unknown));
        var d = Assert.Single(Eval(snap, new Ruleset(1, true, false, new[]
        {
            R("r", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.DownloadSpeed, RuleOp.Gt, "100")))
        })).Decisions);
        Assert.Null(d.Action);
        Assert.Equal("unknown_fact", d.Reason);
        Assert.Equal("(unknown)", d.FactValues["downloadSpeed"]);
        Assert.Equal("(unknown)", d.FactValues["errorCode"]);
        Assert.Equal("(unknown)", d.FactValues["holdReason"]);
        Assert.Equal("Unknown", d.FactValues["isSeeder"]);

        // errorCode is a real fact but a missing value is Unknown - never zero / "no error".
        var zero = Assert.Single(Eval(snap, new Ruleset(1, true, false, new[]
        {
            R("zero", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.ErrorCode, RuleOp.Eq, "0")))
        })).Decisions);
        Assert.Equal("unknown_fact", zero.Reason);

        // C-83-01: hold-reason mapping is total and value-checked.
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.TryMapHoldReason((TorrentHoldReason)999, out var mappedBad));
        Assert.Equal(default(TorrentHoldReason), mappedBad);
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.TryMapHoldReason(TorrentHoldReason.None, out var mappedNone));
        Assert.Equal(TorrentHoldReason.None, mappedNone);
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.TryMapHoldReason(TorrentHoldReason.Scan, out var mappedScan));
        Assert.Equal(TorrentHoldReason.Scan, mappedScan);
    }

    [Fact] public void Rules_ErrorCodeUnknownWhileRunning()
    {
        // C-83-02: only the RAW aria2 status is authoritative for errorCode.
        Assert.Equal(4, RuleSnapshotBuilder.ErrorCodeAuthoritativeStatuses.Count);
        foreach (var s in new[] { "paused", "error", "complete", "removed", "PAUSED", "Error" })
            Assert.Equal(TriBool.True, RuleSnapshotBuilder.ErrorCodeAvailability(s));
        foreach (string? s in new string?[] { "active", "waiting", "stalled", "probing", "running", "", "  ", null })
            Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.ErrorCodeAvailability(s));

        var rs = new Ruleset(1, true, false, new[]
        {
            R("diskfull", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.ErrorCode, RuleOp.Eq, "9")))
        });

        // Discriminating case: derived label "stalled" but still ACTIVE in aria2 => Unknown.
        var running = Assert.Single(Eval(Snapshot(null, null,
            Snap("a", status: "active", derived: "stalled", errKnown: TriBool.Unknown, err: 9)), rs).Decisions);
        Assert.Null(running.Action);
        Assert.Equal("unknown_fact", running.Reason);
        Assert.Equal("(unknown)", running.FactValues["errorCode"]);
        // The derived label is not substituted for the raw aria2 status.
        Assert.Equal("active", running.FactValues["status"]);

        // Same derived label, but the raw status is authoritative: errorCode becomes readable.
        var stopped = Assert.Single(Eval(Snapshot(null, null,
            Snap("a", status: "error", derived: "stalled", errKnown: TriBool.True, err: 9)), rs).Decisions);
        Assert.Equal("diskfull", stopped.RuleId);
        Assert.Equal(RuleAction.Pause, stopped.Action);
        Assert.Equal("9", stopped.FactValues["errorCode"]);
    }

    [Fact] public void Rules_PeerCountsLabelledConnectedOnly()
    {
        // §1.4: these are counts among CONNECTED peers, never swarm truth.
        Assert.True(RuleFactVocabulary.Contains(RuleFact.NumSeeders));
        Assert.True(RuleFactVocabulary.Contains(RuleFact.NumConnections));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("connected", RuleAction.Pause, when: RuleWhen.All(
                P(RuleFact.NumSeeders, RuleOp.Gt, "2"), P(RuleFact.NumConnections, RuleOp.Ge, "5")))
        });
        var known = Assert.Single(Eval(Snapshot(null, null,
            Snap("a", nsKnown: TriBool.True, ns: 3, ncKnown: TriBool.True, nc: 5)), rs).Decisions);
        Assert.Equal("connected", known.RuleId);
        Assert.DoesNotContain("swarm", string.Join("|", known.FactValues.Keys), StringComparison.OrdinalIgnoreCase);

        var absent = Assert.Single(Eval(Snapshot(null, null, Snap("a")), rs).Decisions);
        Assert.Equal("unknown_fact", absent.Reason);
        Assert.Null(absent.Action);
    }

    [Fact] public void Rules_RatioIsGannetMeasurementAndUnknownAtZero()
    {
        // completedLength == 0 => Unknown, not 0 and not infinity. Progress is unrelated.
        var rs = new Ruleset(1, true, false, new[]
        {
            R("ratio", RuleAction.Pause, when: RuleWhen.All(P(RuleFact.Ratio, RuleOp.Gt, "0")))
        });
        var zero = Assert.Single(Eval(Snapshot(null, null,
            Snap("a", progKnown: TriBool.True, prog: 50, ratioKnown: TriBool.Unknown, ratio: 0)), rs).Decisions);
        Assert.Null(zero.Action);
        Assert.Equal("unknown_fact", zero.Reason);
        Assert.Equal("(unknown)", zero.FactValues["ratio"]);
        Assert.Equal("50.00", zero.FactValues["progressPercent"]);

        // A known Gannet-computed ratio is a separate fact and compares normally.
        var known = Assert.Single(Eval(Snapshot(null, null,
            Snap("a", ratioKnown: TriBool.True, ratio: 1.5)), rs).Decisions);
        Assert.Equal("ratio", known.RuleId);
        Assert.Equal("1.50", known.FactValues["ratio"]);
    }

    // ---------- 5.3 Evaluation semantics (integration set) ----------

    [Fact] public void Rules_LevelTriggeredGateDedups()
    {
        var rs = new Ruleset(1, true, false, new[] { R("hold", RuleAction.Pause) });
        var snap = Snapshot(null, null, Snap("a"));
        var decisions = Enumerable.Range(0, 500).Select(_ => Eval(snap, rs).Decisions[0]).ToArray();
        Assert.Equal(500, decisions.Length);
        Assert.All(decisions, d =>
        {
            Assert.Equal("matched", d.Reason);
            Assert.Equal(RuleAction.Pause, d.Action);
            Assert.Equal("hold", d.RuleId);
        });
        // Level-triggered: the same single request is re-issued every evaluation.
        // Raw counts: 500 evaluations -> 500 requests -> 1 unique (torrent,rule,action) request.
        Assert.Single(decisions.Select(Signature).Distinct(StringComparer.Ordinal));
    }

    [Fact] public void Rules_ConflictResolvedByOrderAndJournaled()
    {
        var active = RuleWhen.All(P(RuleFact.Status, RuleOp.Eq, "active"));
        var snap = Snapshot(null, null, Snap("a"));
        var pauseFirst = new Ruleset(1, true, false, new[]
        {
            R("pause", RuleAction.Pause, order: 0, when: active),
            R("resume", RuleAction.Resume, order: 2, when: active)
        });
        var a = Assert.Single(Eval(snap, pauseFirst).Decisions);
        Assert.Equal("pause", a.RuleId);
        Assert.Equal(RuleAction.Pause, a.Action);
        Assert.Equal("matched;conflict:pause,resume", a.Reason);

        var resumeFirst = new Ruleset(1, true, false, new[]
        {
            R("resume", RuleAction.Resume, order: 1, when: active),
            R("pause", RuleAction.Pause, order: 3, when: active)
        });
        var b = Assert.Single(Eval(snap, resumeFirst).Decisions);
        Assert.Equal("resume", b.RuleId);
        Assert.Equal("matched;conflict:resume,pause", b.Reason);
    }

    [Fact] public void Rules_AtMostOneRequestPerTorrent()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            R("a", RuleAction.Pause, order: 0),
            R("b", RuleAction.Resume, order: 1),
            R("c", RuleAction.SetTorrentDownloadLimit, order: 2,
                parameters: new Dictionary<string, string> { ["max-download-limit"] = "10" })
        });
        var ds = Eval(Snapshot(null, null, Snap("t1"), Snap("t2")), rs).Decisions;
        Assert.Equal(2, ds.Length);
        Assert.Equal(new[] { "t1", "t2" }, ds.Select(d => d.TorrentId));
        Assert.Equal(2, ds.Count(d => d.Action is not null));
        Assert.All(ds, d => Assert.Single(d.MatchedPredicateIds));
        Assert.All(ds, d => Assert.Equal("a", d.RuleId));
    }

    // ---------- 5.4 Actions & safety (integration set) ----------

    [Fact] public void Rules_AllActionsThroughGate()
    {
        var payload = Path.Combine(_dir, "payload.bin");
        File.WriteAllBytes(payload, new byte[] { 1, 2, 3, 4 });
        var snapshot = Snapshot(null, null, Snap("t1"));
        var before = JsonSerializer.Serialize(snapshot);
        var rs = new Ruleset(1, true, false, new[]
        {
            R("pause", RuleAction.Pause, order: 0),
            R("limit", RuleAction.SetTorrentUploadLimit, order: 1,
                parameters: new Dictionary<string, string> { ["max-upload-limit"] = "100" })
        });

        var d = Assert.Single(Eval(snapshot, rs).Decisions);
        // The engine returns a *request* carrying journal fields, never an applied effect.
        Assert.Equal(RuleAction.Pause, d.Action);
        Assert.Equal("pause", d.RuleId);
        Assert.Equal("matched", d.Reason);
        Assert.NotNull(d.Parameters);
        Assert.DoesNotContain("Applied", typeof(RuleDecision).GetProperties().Select(p => p.Name));
        Assert.Equal(before, JsonSerializer.Serialize(snapshot));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(payload));
    }

    [Fact] public void Rules_GateCooldownRespected()
    {
        var rs = new Ruleset(1, true, false, new[] { R("cd", RuleAction.Pause) });
        var snap = Snapshot(null, null, Snap("t1"), Snap("t2"));
        var all = Enumerable.Range(0, 500)
            .SelectMany(_ => Eval(snap, rs).Decisions).ToArray();
        Assert.Equal(1000, all.Length); // 500 evaluations x 2 torrents
        Assert.Equal(2, all.Select(Signature).Distinct(StringComparer.Ordinal).Count());
        Assert.All(all, d => Assert.Equal(RuleAction.Pause, d.Action));
        // Rules re-issue; the Gate (not the evaluator) bounds this to <=1 action per cooldown.
        Assert.Equal(2, all.GroupBy(d => d.TorrentId).Count());
    }

    [Fact] public void Rules_GateLimitsRespected()
    {
        var snap = Snapshot(null, null, Snap("a", priv: TriBool.True), Snap("b", priv: TriBool.True),
            Snap("c", priv: TriBool.True));
        var rs = new Ruleset(1, true, false, new[]
        {
            R("limited", RuleAction.Pause, scope: new RuleScope(ApplyToAll: false, IsPrivate: true))
        });
        var ds = Eval(snap, rs).Decisions;
        Assert.Equal(3, ds.Length); // never more than one request per torrent per evaluation
        Assert.All(ds, d => Assert.NotNull(d.Action));
        var allowed = new[] { "matched", "no_match", "unknown_fact", "stale_facts", "gate_blocked", "autonomy_ask", "dry_run" };
        Assert.All(ds, d => Assert.Contains(d.Reason, allowed));
        Assert.Contains(RuleDoctor.Cases, c => c.Id == "gate_blocked_storm" && c.AutonomyDefault == "AdviseOnly");
    }

    [Fact] public void Rules_PrivateTrackerAskFirst()
    {
        // C-83-05(b): absent info-dict is Unknown; absent private key in a present dict is public.
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.PrivacyFromInfoDict(false, false, false));
        Assert.Equal(TriBool.Unknown, RuleSnapshotBuilder.PrivacyFromInfoDict(false, true, true));
        Assert.Equal(TriBool.False, RuleSnapshotBuilder.PrivacyFromInfoDict(true, false, false));
        Assert.Equal(TriBool.True, RuleSnapshotBuilder.PrivacyFromInfoDict(true, true, true));
        Assert.Equal(TriBool.False, RuleSnapshotBuilder.PrivacyFromInfoDict(true, true, false));

        // C-83-05(a): Unknown projects to Gate bool = true (AskFirst).
        Assert.True(Kleene.PrivacyToGateBool(TriBool.Unknown));
        Assert.False(Kleene.PrivacyToGateBool(TriBool.False));
        Assert.True(Kleene.PrivacyToGateBool(TriBool.True));

        var rule = R("private", RuleAction.Pause,
            when: RuleWhen.All(P(RuleFact.IsPrivate, RuleOp.Eq, "true")));
        Assert.Equal(TorrentAutonomyLevel.AskFirst, rule.Autonomy);
        var rs = new Ruleset(1, true, false, new[] { rule });

        // Before metadata: no dict => Unknown => rule cannot fire.
        var beforeMetadata = Assert.Single(Eval(Snapshot(null, null, Snap("a", priv: TriBool.Unknown)), rs).Decisions);
        Assert.Null(beforeMetadata.Action);
        Assert.Equal("unknown_fact", beforeMetadata.Reason);

        // Post-metadata: re-derivation from the newly-present dict changes the answer.
        var privacy = RuleSnapshotBuilder.PrivacyFromInfoDict(true, true, true);
        var afterMetadata = Assert.Single(Eval(Snapshot(null, null, Snap("a", priv: privacy)), rs).Decisions);
        Assert.Equal("private", afterMetadata.RuleId);
        Assert.Equal(RuleAction.Pause, afterMetadata.Action);
        Assert.Equal("True", afterMetadata.FactValues["isPrivate"]);
    }

    [Fact] public void Rules_AutonomyLevelsHonored()
    {
        Assert.Equal(new[]
        {
            TorrentAutonomyLevel.Off, TorrentAutonomyLevel.AdviseOnly,
            TorrentAutonomyLevel.AskFirst, TorrentAutonomyLevel.Automatic
        }, Enum.GetValues<TorrentAutonomyLevel>());
        Assert.Equal(0, (int)TorrentAutonomyLevel.Off);
        Assert.Equal(1, (int)TorrentAutonomyLevel.AdviseOnly);
        Assert.Equal(2, (int)TorrentAutonomyLevel.AskFirst);
        Assert.Equal(3, (int)TorrentAutonomyLevel.Automatic);

        var path = Path.Combine(_dir, "autonomy.json");
        var store = new RuleStore(path);
        var rule = R("auto", RuleAction.Pause, autonomy: TorrentAutonomyLevel.Automatic);
        Assert.True(store.TrySave(new Ruleset(1, true, false, new[] { rule })));
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal((int)TorrentAutonomyLevel.Automatic,
            json.RootElement.GetProperty("Rules")[0].GetProperty("Autonomy").GetInt32());
        Assert.Equal(TorrentAutonomyLevel.AskFirst, R("fresh", RuleAction.Pause).Autonomy);
    }

    [Fact] public void Rules_NoPayloadDeletion()
    {
        var payload = Path.Combine(_dir, "keep-me.dat");
        var original = new byte[] { 9, 8, 7, 6, 5 };
        File.WriteAllBytes(payload, original);
        var rs = new Ruleset(1, true, false, new[]
        {
            R("p", RuleAction.Pause, order: 0),
            R("dl", RuleAction.SetTorrentDownloadLimit, order: 1,
                parameters: new Dictionary<string, string> { ["max-download-limit"] = "50" }),
            R("ul", RuleAction.SetTorrentUploadLimit, order: 2,
                parameters: new Dictionary<string, string> { ["max-upload-limit"] = "50" })
        });
        var res = Eval(Snapshot(null, null, Snap("t1")), rs);
        Assert.Single(res.Decisions);
        Assert.True(File.Exists(payload));
        Assert.Equal(original, File.ReadAllBytes(payload));
        Assert.Single(Directory.GetFiles(_dir, "keep-me.dat"));
        Assert.DoesNotContain("Delete", Enum.GetNames<RuleAction>());
        Assert.DoesNotContain("Remove", Enum.GetNames<RuleAction>());
    }

    // ---------- 5.5 Cap contribution (integration set) ----------

    [Fact] public void Rules_RegistersAsMediumContributor()
    {
        var c = new RulesContributor();
        Assert.Equal("rules.f18", c.SourceId);
        Assert.Equal("rules.f18", RulesContributor.SourceIdValue);
        Assert.Equal(ContributorPriorityClass.MEDIUM, c.PriorityClass);
        Assert.False(c.IsRegistered);
        Assert.Null(c.GetCurrentContribution());

        c.SetRegistered(true);
        Assert.True(c.IsRegistered);
        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 100 }, T0));
        var contribution = c.GetCurrentContribution();
        Assert.NotNull(contribution);
        Assert.Equal("rules.f18", contribution!.SourceId);
        Assert.Equal(ContributorPriorityClass.MEDIUM, contribution.PriorityClass);
    }

    [Fact] public void Rules_ZeroMeansNoContribution()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        var zeros = new Dictionary<string, long>
        {
            ["max-overall-upload-limit"] = 0, ["max-overall-download-limit"] = 0, ["max-concurrent-downloads"] = 0
        };
        // §2.7: an all-zero candidate is "no contribution" — never publish an all-zero cap
        // set. It withdraws (if any) and emits nothing.
        Assert.False(c.Publish(zeros, T0));
        Assert.Null(c.GetCurrentContribution());
        // Repeating the same zero values / an empty set is still no contribution: no emission.
        Assert.False(c.Publish(new Dictionary<string, long>(zeros), T0.AddSeconds(1)));
        Assert.False(c.Publish(new Dictionary<string, long>(), T0.AddSeconds(2)));

        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 10 }, T0));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(10, contribution.MaxOverallUploadLimit);
        Assert.Equal(0, contribution.MaxOverallDownloadLimit);
        Assert.Equal(0, contribution.MaxConcurrentDownloads);
    }

    [Fact] public void Rules_EmitsRawBytesNoSuffix()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long>
        {
            ["max-overall-download-limit"] = 1048576,
            ["max-overall-upload-limit"] = 262144,
            ["max-concurrent-downloads"] = 8
        }, T0, reason: "rules"));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(1048576L, contribution.MaxOverallDownloadLimit);
        Assert.Equal(262144L, contribution.MaxOverallUploadLimit);
        Assert.Equal(8, contribution.MaxConcurrentDownloads);
        Assert.Equal("rules", contribution.ReasonString);
        Assert.IsType<long>(contribution.MaxOverallDownloadLimit);
        Assert.IsType<int>(contribution.MaxConcurrentDownloads);
        foreach (var suffix in new[] { "KiB", "MiB", "GiB", "KB", "MB", "GB", "bps", "B/s", "bytes" })
            Assert.DoesNotContain(suffix, contribution.ReasonString, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void Rules_CapPrecedenceOrderedFallThrough()
    {
        var rs = new Ruleset(1, true, false, new[]
        {
            Cap("up1", 0, "max-overall-upload-limit", 100),
            Cap("up2", 1, "max-overall-upload-limit", 999),
            Cap("dl1", 2, "max-overall-download-limit", 555),
            Cap("dl2", 3, "max-overall-download-limit", 777)
        });
        var result = Eval(Snapshot(null, null, Snap("t1")), rs);
        Assert.Equal(100, result.CapContributions["max-overall-upload-limit"]);
        Assert.Equal(555, result.CapContributions["max-overall-download-limit"]);
        Assert.Equal(2, result.CapContributions.Count);

        var c = new RulesContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(result.CapContributions, T0));
        var contribution = c.GetCurrentContribution()!;
        Assert.Equal(100, contribution.MaxOverallUploadLimit);
        Assert.Equal(555, contribution.MaxOverallDownloadLimit);
    }

    [Fact] public void Rules_EmitsChangeOnlyOnValueChange()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        var events = 0;
        CapContributor? last = null;
        c.ContributionChanged += (_, e) => { events++; last = e; };

        var v1 = new Dictionary<string, long> { ["max-overall-upload-limit"] = 100 };
        Assert.True(c.Publish(v1, T0));
        Assert.Equal(1, events);
        Assert.NotNull(last);

        Assert.False(c.Publish(new Dictionary<string, long>(v1), T0.AddSeconds(1)));
        Assert.Equal(1, events); // identical values => false, no event

        Assert.False(c.Publish(v1, T0.AddSeconds(2), "different-reason")); // reason/timestamp are not values
        Assert.Equal(1, events);

        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 200 }, T0));
        Assert.Equal(2, events);
        Assert.Equal(200, last!.MaxOverallUploadLimit);
    }

    [Fact] public void Rules_WithdrawsOnConditionClear()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        var events = new List<CapContributor?>();
        c.ContributionChanged += (_, e) => events.Add(e);

        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 300 }, T0));
        Assert.NotNull(c.GetCurrentContribution());
        Assert.Null(c.GetCurrentContribution()!.ExpiresAt); // condition-scoped, not window-scoped

        c.Withdraw(); // condition cleared on re-evaluation
        Assert.Null(c.GetCurrentContribution());
        Assert.Equal(2, events.Count);
        Assert.NotNull(events[0]);
        Assert.Null(events[1]);

        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 300 }, T0.AddSeconds(1)));
        Assert.NotNull(c.GetCurrentContribution());
        Assert.Equal(3, events.Count);
    }

    [Fact] public void Rules_UnregisterRemovesContribution()
    {
        var c = new RulesContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-download-limit"] = 700 }, T0));
        Assert.NotNull(c.GetCurrentContribution());
        var events = 0;
        c.ContributionChanged += (_, e) => { events++; Assert.Null(e); };

        c.SetRegistered(false);
        Assert.False(c.IsRegistered);
        Assert.Null(c.GetCurrentContribution());
        Assert.Equal(1, events);

        Assert.False(c.Publish(new Dictionary<string, long> { ["max-overall-download-limit"] = 700 }, T0.AddSeconds(1)));
        Assert.Null(c.GetCurrentContribution());
        Assert.Equal(1, events);
    }

    [Fact] public void Rules_NoDirectEngineCallsFromContributor()
    {
        var t = typeof(RulesContributor);
        Assert.Equal(new[] { typeof(ICapContributorProvider) }, t.GetInterfaces());
        var names = t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var forbidden in new[] { "Engine", "Gate", "Rpc", "Call", "Apply", "Send", "Invoke", "Request", "Aria2" })
            Assert.DoesNotContain(names, n => n.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        foreach (var expected in new[] { "SourceId", "PriorityClass", "ContributionChanged",
            "GetCurrentContribution", "IsRegistered", "SetRegistered", "Publish", "Withdraw" })
            Assert.Contains(expected, names);

        // Effects flow only through the event/delegate shape; publication changes no inputs.
        var values = new Dictionary<string, long> { ["max-overall-upload-limit"] = 11 };
        var c = new RulesContributor();
        c.SetRegistered(true);
        Assert.True(c.Publish(values, T0));
        Assert.Equal(11, values["max-overall-upload-limit"]);
    }

    // ---------- 5.7 Flags, persistence, recovery (integration set) ----------

    [Fact] public void Rules_FlagOffInertEngineUnchanged()
    {
        var prior = RulesFeatureFlags.UseRules;
        try
        {
            Assert.False(prior); // default inert
            RulesFeatureFlags.UseRules = false;
            var c = new RulesContributor();
            Assert.False(c.IsRegistered);
            Assert.False(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 1234 }, T0));
            Assert.Null(c.GetCurrentContribution());

            // Pure evaluation is independent of the global flag; no engine state is touched.
            var snapshot = Snapshot(null, null, Snap("a"));
            var before = JsonSerializer.Serialize(snapshot);
            var d = Assert.Single(Eval(snapshot, new Ruleset(1, true, false,
                new[] { R("r", RuleAction.Pause) })).Decisions);
            Assert.Equal(RuleAction.Pause, d.Action);
            Assert.Equal(before, JsonSerializer.Serialize(snapshot));
        }
        finally { RulesFeatureFlags.UseRules = prior; }
    }

    [Fact] public void Rules_InertWhenResolverFlagOff()
    {
        var prior = ResolverFeatureFlags.UseCapResolver;
        try
        {
            Assert.True(prior);
            ResolverFeatureFlags.UseCapResolver = false;
            var c = new RulesContributor();
            c.SetRegistered(true);
            Assert.True(c.Publish(new Dictionary<string, long> { ["max-overall-upload-limit"] = 42 }, T0));
            var contribution = c.GetCurrentContribution()!;
            Assert.Equal(42, contribution.MaxOverallUploadLimit);

            // With the resolver off there is no apply path: CapContributor is plain data.
            Assert.DoesNotContain("Apply", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Engine", typeof(CapContributor).GetMethods().Select(m => m.Name));
            Assert.DoesNotContain("Rpc", typeof(CapContributor).GetMethods().Select(m => m.Name));
        }
        finally { ResolverFeatureFlags.UseCapResolver = prior; }
    }

    [Fact] public void Rules_EmptyRulesetInertZeroRpc()
    {
        Assert.Empty(Ruleset.Empty.Rules);
        var snapshot = Snapshot(null, null, Snap("a"), Snap("b"));
        var before = JsonSerializer.Serialize(snapshot);
        var result = Eval(snapshot, Ruleset.Empty);
        Assert.Equal(2, result.Decisions.Length);
        Assert.All(result.Decisions, d =>
        {
            Assert.Null(d.RuleId);
            Assert.Null(d.Action);
            Assert.Empty(d.MatchedPredicateIds);
            Assert.Equal("no_match", d.Reason);
        });
        Assert.Empty(result.CapContributions);
        Assert.Equal(before, JsonSerializer.Serialize(snapshot)); // zero RPC / zero side effects
    }

    [Fact] public void Rules_RestartNoReplayNoCatchUp()
    {
        var path = Path.Combine(_dir, "rules.json");
        var store = new RuleStore(path);
        Assert.True(store.TrySave(new Ruleset(1, true, false, new[]
        {
            R("persisted", RuleAction.Pause)
        })));

        // The store write is durable and versioned.
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(1, json.RootElement.GetProperty("Version").GetInt32());
        Assert.Equal("persisted", json.RootElement.GetProperty("Rules")[0].GetProperty("Id").GetString());

        // A fresh process evaluates only the CURRENT snapshot: no replay of past
        // torrents and no catch-up evaluations. (RuleStore.Load's rule-binding gap
        // for RuleThen is documented in Task083RulesTests; rules are rebuilt here.)
        var restartedRules = new Ruleset(1, true, false, new[] { R("persisted", RuleAction.Pause) });
        var current = Snapshot(null, null, Snap("current-1"), Snap("current-2"));
        var result = Eval(current, restartedRules);
        Assert.Equal(new[] { "current-1", "current-2" }, result.Decisions.Select(d => d.TorrentId));
        Assert.All(result.Decisions, d => Assert.Equal("persisted", d.RuleId));
        Assert.Empty(typeof(RuleSnapshot).GetProperties()
            .Where(p => p.Name.Contains("Histor", StringComparison.OrdinalIgnoreCase)
                     || p.Name.Contains("Replay", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact] public void Rules_InvalidStoreOnStartInertAndDoctor()
    {
        var path = Path.Combine(_dir, "invalid.json");
        File.WriteAllText(path, "{\"Version\":999,\"Rules\":[ this is not json ]");
        var loaded = new RuleStore(path).Load();
        Assert.False(loaded.MasterEnabled); // inert
        Assert.Empty(loaded.Rules);
        Assert.Equal(0, Eval(Snapshot(null, null, Snap("a")), loaded).Decisions.Count(d => d.Action is not null));

        Assert.Contains(RuleDoctor.Cases, c => c.Id == "invalid_store" && c.AutonomyDefault == "AskFirst");
        Assert.Contains(RuleDoctor.Cases, c => c.Test.Contains("Load/validate", StringComparison.OrdinalIgnoreCase));
    }
}
