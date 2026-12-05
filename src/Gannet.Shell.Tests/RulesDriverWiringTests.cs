using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Settings;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.83 (F18 / SLICE 4): production driver wiring pins and runtime tests
// for RulesHost, RulesService, DownloadManager.RulesPollHook, and SettingsService.
public sealed class RulesDriverWiringTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public RulesDriverWiringTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---------------- Source-text wiring pins ----------------

    [SkippableFact]
    public void SettingsService_ConstructsRulesHostAfterRules_AndWiresRulesPollHook()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");

        var rulesIdx = source.IndexOf("Rules = new RulesService(", StringComparison.Ordinal);
        var hostIdx = source.IndexOf("RulesHost = new RulesHost(Rules);", StringComparison.Ordinal);
        var hookIdx = source.IndexOf("DownloadManager.RulesPollHook =", StringComparison.Ordinal);

        Assert.True(rulesIdx >= 0, "Expected RulesService construction in SettingsService.");
        Assert.True(hostIdx > rulesIdx, "Expected RulesHost constructed after Rules.");
        Assert.True(hookIdx > hostIdx, "Expected DownloadManager.RulesPollHook wired to RulesHost.");
        Assert.Contains("public RulesHost RulesHost { get; }", source, StringComparison.Ordinal);

        // Startup must honour the persisted master; without this the in-memory
        // flag resets to false and enabled rules stop after a restart.
        var activateIdx = source.IndexOf("Rules.ActivatePersistedIfEnabled();", StringComparison.Ordinal);
        Assert.True(activateIdx > rulesIdx, "Expected persisted-rules activation after Rules construction.");
    }

    [SkippableFact]
    public void RulesService_ActivatesPersistedMasterOnStartup_AndStaysOffWithoutStore()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            RulesFeatureFlags.UseRules = false;
            using var journal = new TorrentJournal(Path.Combine(_dir, "startup.db"));
            var resolver = new CapResolver(journal);

            var fresh = new RulesService(_dir, journal, resolver, () => null);
            Assert.False(fresh.ActivatePersistedIfEnabled());
            Assert.False(RulesFeatureFlags.UseRules);

            Assert.True(fresh.Store.TrySave(new Ruleset(1, true, false, Array.Empty<Rule>())));
            var restarted = new RulesService(_dir, journal, resolver, () => null);
            Assert.True(restarted.ActivatePersistedIfEnabled());
            Assert.True(RulesFeatureFlags.UseRules);
            Assert.True(restarted.Enabled);
            Assert.True(restarted.Contributor.IsRegistered);

            Assert.True(restarted.SetMasterEnabled(false));
            var afterDisable = new RulesService(_dir, journal, resolver, () => null);
            Assert.False(afterDisable.ActivatePersistedIfEnabled());
            Assert.False(RulesFeatureFlags.UseRules);
            Assert.False(afterDisable.Contributor.IsRegistered);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public void SettingsService_Dispose_DisposesRulesHost()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        var disposeBody = ExtractMethodBlock(source, "public void Dispose()");

        Assert.Contains("RulesHost.Dispose();", disposeBody, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void DownloadManager_TellStatusAsync_PopulatesRulesPollHookWithNarrowKeysAndPrivacy()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");

        Assert.Contains("public sealed record RulesPollObservation(", source, StringComparison.Ordinal);
        Assert.Contains("public static Action<IReadOnlyList<RulesPollObservation>>? RulesPollHook;", source, StringComparison.Ordinal);
        Assert.Contains("RulesPollHook(new[]", source, StringComparison.Ordinal);
        Assert.Contains("SwarmPrivacyHook?.Invoke(gid)", source, StringComparison.Ordinal);

        var hookBlockStart = source.IndexOf("if (RulesPollHook is not null", StringComparison.Ordinal);
        Assert.True(hookBlockStart >= 0, "Expected RulesPollHook population in TellStatusAsync.");
        var hookSnippet = source.Substring(hookBlockStart, Math.Min(900, source.Length - hookBlockStart));
        Assert.DoesNotContain("getPeers", hookSnippet, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bitfield", hookSnippet, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void RulesHost_CallsRulesServiceEvaluateAndApply_WithoutDispatcherTimer()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "RulesHost.cs");

        Assert.Contains("_rules.Evaluate(", source, StringComparison.Ordinal);
        Assert.Contains("_rules.Apply(", source, StringComparison.Ordinal);
        Assert.Contains("_rules.PublishContribution(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherTimer", source, StringComparison.Ordinal);
        Assert.DoesNotContain("getPeers", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bitfield", source, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void DownloadManager_RulesPollHook_CopiesUploadLengthWithoutForbiddenKeys()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        var hookBlockStart = source.IndexOf("if (RulesPollHook is not null", StringComparison.Ordinal);
        Assert.True(hookBlockStart >= 0, "Expected RulesPollHook population in TellStatusAsync.");
        var hookBlockEnd = source.IndexOf("catch { /* a rules hook", hookBlockStart, StringComparison.Ordinal);
        Assert.True(hookBlockEnd > hookBlockStart, "Expected catch block after RulesPollHook.");
        var hookSnippet = source.Substring(hookBlockStart, hookBlockEnd - hookBlockStart);

        Assert.Contains("\"uploadLength\"", hookSnippet, StringComparison.Ordinal);
        Assert.Contains("LaneId: row.Queue", hookSnippet, StringComparison.Ordinal);
        Assert.Contains("HoldReason:", hookSnippet, StringComparison.Ordinal);
        Assert.DoesNotContain("getPeers", hookSnippet, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bitfield", hookSnippet, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void RulesHost_DerivesRatioFromUploadLength_SourcePin()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "RulesHost.cs");
        Assert.Contains("ParseNonNegativeLong(status, \"uploadLength\")", source, StringComparison.Ordinal);
        Assert.Contains("Gannet derivation", source, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void RulesService_Apply_EmitsRulesDecision_SourcePin()
    {
        var serviceSource = ReadRepoFile("src", "Gannet.Shell", "RulesService.cs");
        Assert.Contains("JournalEvent.Create(\"rules.decision\"", serviceSource, StringComparison.Ordinal);
    }

    // ---------------- Runtime driver tests ----------------

    [SkippableFact]
    public void RulesHost_BuildSnapshot_MapsMissingAndRunningValuesToUnknown()
    {
        var obs = new DownloadManager.RulesPollObservation(
            Gid: "gid-1",
            Status: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active",
                ["errorCode"] = "9"
            },
            IsPrivate: false,
            HasMetadata: false,
            LaneId: null,
            ActiveCount: 1,
            EngineRunning: true);

        var snap = RulesHost.BuildSnapshot(new[] { obs }, T0, _ => (TorrentHoldReason)999);
        Assert.Equal(T0, snap.BuiltAtUtc);
        Assert.Equal(RuleSnapshotBuilder.DefaultMaxFactAge, snap.MaxFactAge);

        var t = Assert.Single(snap.Torrents);
        Assert.Equal("gid-1", t.TorrentId);
        Assert.Equal("active", t.Status);
        Assert.Equal(TriBool.Unknown, t.IsSeeder);
        Assert.Equal(TriBool.Unknown, t.DownloadSpeedKnown);
        Assert.Equal(TriBool.Unknown, t.UploadSpeedKnown);
        Assert.Equal(TriBool.Unknown, t.ProgressKnown);
        Assert.Equal(TriBool.Unknown, t.RatioKnown);
        Assert.Equal(TriBool.Unknown, t.NumSeedersKnown);
        Assert.Equal(TriBool.Unknown, t.NumConnectionsKnown);
        Assert.Equal(TriBool.Unknown, t.ErrorCodeKnown);
        Assert.Equal(TriBool.Unknown, t.IsPrivate);
        Assert.Equal(TriBool.Unknown, t.HoldReasonKnown);
        Assert.Equal(T0, t.CoreAsOf);
        Assert.Equal(T0, t.PrivacyAsOf);
    }

    [SkippableFact]
    public void RulesHost_BuildSnapshot_UsesObservedLaneAndHoldReason()
    {
        var obs = new DownloadManager.RulesPollObservation(
            Gid: "gid-live-facts",
            Status: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active"
            },
            IsPrivate: false,
            HasMetadata: true,
            LaneId: "General",
            ActiveCount: 1,
            EngineRunning: true,
            HoldReason: TorrentHoldReason.None);

        // The provider deliberately returns an invalid value to prove the live
        // observation wins instead of being overwritten by fallback wiring.
        var snap = RulesHost.BuildSnapshot(new[] { obs }, T0, _ => (TorrentHoldReason)999);
        var t = Assert.Single(snap.Torrents);

        Assert.Equal("General", t.LaneId);
        Assert.Equal(TriBool.True, t.HoldReasonKnown);
        Assert.Equal(TorrentHoldReason.None, t.HoldReason);
    }

    [SkippableFact]
    public void DownloadManager_TellStatusAsync_PublishesQueueLaneAndObservedHoldReason()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        var start = source.IndexOf("new RulesPollObservation(", StringComparison.Ordinal);
        Assert.True(start >= 0, "Expected RulesPollObservation in TellStatusAsync.");
        var snippet = source.Substring(start, Math.Min(900, source.Length - start));

        Assert.Contains("LaneId: row.Queue", snippet, StringComparison.Ordinal);
        Assert.Contains("HoldReason:", snippet, StringComparison.Ordinal);
        Assert.Contains("TorrentHoldReason.None", snippet, StringComparison.Ordinal);
        Assert.DoesNotContain("LaneId: null", snippet, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task RulesHost_FiveSecondSettle_SuppressesEarlyEvaluationAndRunsOffPollThread()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            using var journal = new TorrentJournal(Path.Combine(_dir, "settle.db"));
            var resolver = new CapResolver(journal);
            var service = new RulesService(_dir, journal, resolver, () => null);
            Assert.True(service.Store.TrySave(new Ruleset(1, true, false, new[]
            {
                new Rule("r1", "r1", true, 0, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.ContributeGlobalCap,
                        new Dictionary<string, string> { ["max-overall-upload-limit"] = "50000" }))
            })));

            service.SetEnabled(true);
            using var host = new RulesHost(service);

            var pollThreadId = Environment.CurrentManagedThreadId;
            int? workerThreadId = null;
            host.DecisionsPublished += (_, _) => workerThreadId = Environment.CurrentManagedThreadId;

            var obs = new[]
            {
                new DownloadManager.RulesPollObservation(
                    "gid-settle",
                    new Dictionary<string, string> { ["status"] = "active" },
                    IsPrivate: false,
                    HasMetadata: true,
                    LaneId: null,
                    ActiveCount: 1,
                    EngineRunning: true)
            };

            host.OnEnginePoll(obs, T0);
            host.OnEnginePoll(obs, T0.AddSeconds(2));
            host.OnEnginePoll(obs, T0.AddSeconds(4));
            await host.FlushAsync();

            Assert.Empty(host.LatestDecisions);
            Assert.Empty(journal.Query(kind: "rules.evaluation"));
            Assert.Null(resolver.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value == 50000 ? "hit" : null);

            host.OnEnginePoll(obs, T0.AddSeconds(5));
            await host.FlushAsync();

            Assert.Single(host.LatestDecisions);
            Assert.Single(journal.Query(kind: "rules.evaluation"));
            Assert.NotNull(workerThreadId);
            Assert.NotEqual(pollThreadId, workerThreadId);

            var effective = resolver.GetEffectiveCaps(T0.AddSeconds(5));
            Assert.Equal(50000L, effective.MaxOverallUploadLimit.Value);
            Assert.Contains(RulesContributor.SourceIdValue, effective.MaxOverallUploadLimit.BindingSources);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public void RulesService_Apply_EmitsEdgeTriggeredEventsAndEvaluationCounts()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            using var journal = new TorrentJournal(Path.Combine(_dir, "edges.db"));
            var resolver = new CapResolver(journal);
            var engineCalls = 0;
            var service = new RulesService(_dir, journal, resolver, () =>
            {
                engineCalls++;
                return null;
            });

            var ruleset = new Ruleset(1, true, false, new[]
            {
                new Rule("slow", "slow", true, 0, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.DownloadSpeed, RuleOp.Lt, "100")),
                    new RuleThen(RuleAction.Pause),
                    TorrentAutonomyLevel.Automatic)
            });
            Assert.True(service.Store.TrySave(ruleset));
            service.SetEnabled(true);

            RuleSnapshot Snap(long speed) => RulesHost.BuildSnapshot(new[]
            {
                new DownloadManager.RulesPollObservation(
                    "gid-edge",
                    new Dictionary<string, string>
                    {
                        ["status"] = "active",
                        ["downloadSpeed"] = speed.ToString()
                    },
                    IsPrivate: false,
                    HasMetadata: true,
                    LaneId: null,
                    ActiveCount: 1,
                    EngineRunning: true)
            }, T0);

            var r1 = service.Apply(service.Evaluate(Snap(10), T0), T0);
            var r2 = service.Apply(service.Evaluate(Snap(20), T0), T0);
            Assert.Equal(1, r1.Blocked);
            Assert.Equal(1, r2.Blocked);
            Assert.Equal(2, engineCalls);
            Assert.Single(journal.Query(kind: "rules.triggered"));
            Assert.Empty(journal.Query(kind: "rules.cleared"));
            Assert.Equal(2, journal.Query(kind: "rules.evaluation").Count);

            var r3 = service.Apply(service.Evaluate(Snap(500), T0), T0);
            var r4 = service.Apply(service.Evaluate(Snap(600), T0), T0);
            Assert.Equal(0, r3.Blocked);
            Assert.Equal(0, r4.Blocked);
            Assert.Single(journal.Query(kind: "rules.triggered"));
            Assert.Single(journal.Query(kind: "rules.cleared"));
            Assert.Equal(4, journal.Query(kind: "rules.evaluation").Count);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public async Task RulesHost_DisabledOrDryRun_ProducesNoEngineCallAndNoContribution()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            RulesFeatureFlags.UseRules = false;
            using var journal = new TorrentJournal(Path.Combine(_dir, "inert.db"));
            var resolver = new CapResolver(journal);
            var engineCalls = 0;
            var service = new RulesService(_dir, journal, resolver, () =>
            {
                engineCalls++;
                return null;
            });
            Assert.True(service.Store.TrySave(new Ruleset(1, true, false, new[]
            {
                new Rule("pause", "pause", true, 0, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.Pause),
                    TorrentAutonomyLevel.Automatic),
                new Rule("cap", "cap", true, 1, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.ContributeGlobalCap,
                        new Dictionary<string, string> { ["max-overall-upload-limit"] = "4096" }))
            })));

            using var host = new RulesHost(service);
            var obs = new[]
            {
                new DownloadManager.RulesPollObservation(
                    "gid-inert",
                    new Dictionary<string, string> { ["status"] = "active" },
                    IsPrivate: false,
                    HasMetadata: true,
                    LaneId: null,
                    ActiveCount: 1,
                    EngineRunning: true)
            };

            // Inert by default when UseRules == false.
            host.OnEnginePoll(obs, T0);
            host.OnEnginePoll(obs, T0.AddSeconds(5));
            await host.FlushAsync();
            Assert.Empty(host.LatestDecisions);
            Assert.Empty(journal.Query(kind: "rules.evaluation"));
            Assert.Equal(0, engineCalls);
            Assert.Equal(0, resolver.GetEffectiveCaps(T0).MaxOverallUploadLimit.Value);

            // Persist DryRun = true and enable flag: evaluates & journals dry-run, zero engine calls, zero C1 cap.
            Assert.True(service.SetDryRun(true));
            Assert.True(service.Store.Load().DryRun);
            service.SetEnabled(true);

            host.OnEnginePoll(obs, T0.AddSeconds(10));
            host.OnEnginePoll(obs, T0.AddSeconds(15));
            await host.FlushAsync();

            Assert.Equal(0, engineCalls);
            Assert.Equal(0, resolver.GetEffectiveCaps(T0.AddSeconds(15)).MaxOverallUploadLimit.Value);
            Assert.Single(journal.Query(kind: "rules.dryrun_decision"));
            Assert.Single(journal.Query(kind: "rules.evaluation"));

            // Persist MasterEnabled = false round-trips cleanly.
            Assert.True(service.SetMasterEnabled(false));
            Assert.False(service.Store.Load().MasterEnabled);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public void RulesHost_BuildSnapshot_DerivesRatioOnlyWhenUploadAndPositiveCompletedPresent()
    {
        var obsKnown = new DownloadManager.RulesPollObservation(
            Gid: "gid-ratio-known",
            Status: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active",
                ["uploadLength"] = "1500",
                ["completedLength"] = "1000"
            },
            IsPrivate: false,
            HasMetadata: true,
            LaneId: null,
            ActiveCount: 1,
            EngineRunning: true);

        var obsMissingUpload = obsKnown with
        {
            Gid = "gid-ratio-missing",
            Status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active",
                ["completedLength"] = "1000"
            }
        };

        var obsZeroCompleted = obsKnown with
        {
            Gid = "gid-ratio-zero",
            Status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active",
                ["uploadLength"] = "1500",
                ["completedLength"] = "0"
            }
        };

        var snap = RulesHost.BuildSnapshot(new[] { obsKnown, obsMissingUpload, obsZeroCompleted }, T0);
        Assert.Equal(3, snap.Torrents.Length);

        Assert.Equal(TriBool.True, snap.Torrents[0].RatioKnown);
        Assert.Equal(1.5, snap.Torrents[0].Ratio, precision: 6);
        Assert.Equal(TriBool.Unknown, snap.Torrents[1].RatioKnown);
        Assert.Equal(0.0, snap.Torrents[1].Ratio);
        Assert.Equal(TriBool.Unknown, snap.Torrents[2].RatioKnown);
        Assert.Equal(0.0, snap.Torrents[2].Ratio);

        var ruleset = new Ruleset(1, true, false, new[]
        {
            new Rule("ratio-rule", "ratio-rule", true, 0, new RuleScope(),
                RuleWhen.All(new RulePredicate(RuleFact.Ratio, RuleOp.Ge, "1.5")),
                new RuleThen(RuleAction.Pause),
                TorrentAutonomyLevel.Automatic)
        });
        var eval = RuleEvaluator.Evaluate(snap, ruleset, T0);
        Assert.Equal("ratio-rule", eval.Decisions[0].RuleId);
        Assert.Equal("matched", eval.Decisions[0].Reason);
        Assert.Null(eval.Decisions[1].RuleId);
        Assert.Equal("unknown_fact", eval.Decisions[1].Reason);
        Assert.Null(eval.Decisions[2].RuleId);
        Assert.Equal("unknown_fact", eval.Decisions[2].Reason);
    }

    [SkippableFact]
    public void RulesHost_BuildSnapshot_PreservesHoldReasonAndLaneUnknownWhenNoSourceExists()
    {
        var obs = new DownloadManager.RulesPollObservation(
            Gid: "gid-honesty",
            Status: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = "active"
            },
            IsPrivate: false,
            HasMetadata: true,
            LaneId: null,
            ActiveCount: 1,
            EngineRunning: true);

        var snap = RulesHost.BuildSnapshot(new[] { obs }, T0);
        var t = Assert.Single(snap.Torrents);
        Assert.Null(t.LaneId);
        Assert.Equal(TriBool.Unknown, t.HoldReasonKnown);

        var ruleset = new Ruleset(1, true, false, new[]
        {
            new Rule("hold-rule", "hold-rule", true, 0, new RuleScope(),
                RuleWhen.All(new RulePredicate(RuleFact.HoldReason, RuleOp.Eq, nameof(TorrentHoldReason.None))),
                new RuleThen(RuleAction.Pause)),
            new Rule("lane-rule", "lane-rule", true, 1, new RuleScope(),
                RuleWhen.All(new RulePredicate(RuleFact.Lane, RuleOp.Eq, "bulk")),
                new RuleThen(RuleAction.Pause))
        });
        var decision = Assert.Single(RuleEvaluator.Evaluate(snap, ruleset, T0).Decisions);
        Assert.Null(decision.RuleId);
        Assert.Null(decision.Action);
        Assert.Equal("unknown_fact", decision.Reason);
    }

    [SkippableFact]
    public void RulesService_Apply_EmitsOneRulesDecisionPerEvaluationDecisionWithRedactedEvidence()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            using var journal = new TorrentJournal(Path.Combine(_dir, "decisions.db"));
            var resolver = new CapResolver(journal);
            var service = new RulesService(_dir, journal, resolver, () => null);
            var ruleset = new Ruleset(1, true, false, new[]
            {
                new Rule("pause-active", "pause-active", true, 0, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.Pause),
                    TorrentAutonomyLevel.AdviseOnly)
            });
            Assert.True(service.Store.TrySave(ruleset));
            service.SetEnabled(true);

            var snap = RulesHost.BuildSnapshot(new[]
            {
                new DownloadManager.RulesPollObservation(
                    "gid-match?passkey=SECRET_TOKEN_999",
                    new Dictionary<string, string> { ["status"] = "active" },
                    IsPrivate: false, HasMetadata: true, LaneId: null, ActiveCount: 1, EngineRunning: true),
                new DownloadManager.RulesPollObservation(
                    "gid-nomatch",
                    new Dictionary<string, string> { ["status"] = "paused" },
                    IsPrivate: false, HasMetadata: true, LaneId: null, ActiveCount: 0, EngineRunning: true)
            }, T0);

            service.Apply(service.Evaluate(snap, T0), T0);

            var decisions = journal.Query(kind: "rules.decision");
            Assert.Equal(2, decisions.Count);
            Assert.All(decisions, ev =>
            {
                Assert.True(RulesJournalKinds.IsRulesKind(ev.kind));
                Assert.Contains("\"torrent\"", ev.evidence_json);
                Assert.Contains("\"reason\"", ev.evidence_json);
                Assert.Contains("\"dry_run\"", ev.evidence_json);
                Assert.DoesNotContain("SECRET_TOKEN_999", ev.evidence_json);
            });
            Assert.Contains("\"rule\":\"pause-active\"", decisions[0].evidence_json);
            Assert.Contains("\"action\":\"Pause\"", decisions[0].evidence_json);
            Assert.Contains("\"reason\":\"no_match\"", decisions[1].evidence_json);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public async Task RulesService_DisablingRules_WithdrawsC1Contribution()
    {
        var priorFlag = RulesFeatureFlags.UseRules;
        try
        {
            using var journal = new TorrentJournal(Path.Combine(_dir, "withdraw.db"));
            var resolver = new CapResolver(journal);
            var service = new RulesService(_dir, journal, resolver, () => null);
            Assert.True(service.Store.TrySave(new Ruleset(1, true, false, new[]
            {
                new Rule("cap-rule-1", "cap-rule-1", true, 0, new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.ContributeGlobalCap,
                        new Dictionary<string, string> { ["max-overall-download-limit"] = "1048576" }))
            })));

            using var host = new RulesHost(service);
            var obs = new[]
            {
                new DownloadManager.RulesPollObservation(
                    "gid-cap",
                    new Dictionary<string, string> { ["status"] = "active" },
                    IsPrivate: false, HasMetadata: true, LaneId: null, ActiveCount: 1, EngineRunning: true)
            };

            service.SetEnabled(true);
            host.OnEnginePoll(obs, T0);
            host.OnEnginePoll(obs, T0.AddSeconds(5));
            await host.FlushAsync();

            var activeCaps = resolver.GetEffectiveCaps(T0.AddSeconds(5));
            Assert.Equal(1048576L, activeCaps.MaxOverallDownloadLimit.Value);
            Assert.Contains(RulesContributor.SourceIdValue, activeCaps.MaxOverallDownloadLimit.BindingSources);

            service.SetEnabled(false);
            var afterDisable = resolver.GetEffectiveCaps(T0.AddSeconds(6));
            Assert.Equal(0L, afterDisable.MaxOverallDownloadLimit.Value);
            Assert.Empty(afterDisable.MaxOverallDownloadLimit.BindingSources);

            // Re-enable and apply, then disable via MasterEnabled alone (without another poll).
            service.SetEnabled(true);
            host.OnEnginePoll(obs, T0.AddSeconds(10));
            host.OnEnginePoll(obs, T0.AddSeconds(15));
            await host.FlushAsync();
            Assert.Equal(1048576L, resolver.GetEffectiveCaps(T0.AddSeconds(15)).MaxOverallDownloadLimit.Value);

            Assert.True(service.SetMasterEnabled(false));
            var afterMasterDisable = resolver.GetEffectiveCaps(T0.AddSeconds(16));
            Assert.Equal(0L, afterMasterDisable.MaxOverallDownloadLimit.Value);
            Assert.Empty(afterMasterDisable.MaxOverallDownloadLimit.BindingSources);
        }
        finally
        {
            RulesFeatureFlags.UseRules = priorFlag;
        }
    }

    [SkippableFact]
    public void SettingsService_ApplyResolvedCap_OnlyMarksAppliedOnSuccessReceipt_SourcePin()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        var applyBody = ExtractMethodBlock(source, "private void ApplyResolvedCap(string option, long value)");
        var coreBody = ExtractMethodBlock(source, "public static SettingApplyReceipt? ApplyResolvedCapWithDebouncer(");

        Assert.Contains("ApplyResolvedCapWithDebouncer(", applyBody, StringComparison.Ordinal);
        Assert.DoesNotContain("_capsDebouncer.MarkApplied(", applyBody, StringComparison.Ordinal);

        var statusCheckIdx = coreBody.IndexOf("if (receipt.Status is \"applied\" or \"applied_normalized\")", StringComparison.Ordinal);
        var markIdx = coreBody.IndexOf("capsDebouncer.MarkApplied(option, value);", StringComparison.Ordinal);
        var removeIdx = coreBody.IndexOf("optionDebouncers.Remove(option);", StringComparison.Ordinal);

        Assert.True(statusCheckIdx >= 0, "Expected receipt status check for applied / applied_normalized.");
        Assert.True(markIdx > statusCheckIdx, "Expected capsDebouncer.MarkApplied guarded by applied status.");
        Assert.True(removeIdx > markIdx, "Expected failed option debouncer cleanup so 1s driver retries after stability.");
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("deferred")]
    [InlineData("engine_error")]
    [InlineData("drift_detected")]
    public void SettingsService_ApplyResolvedCapWithDebouncer_DoesNotMarkAppliedOnNonSuccess_AndRetriesAfterStability(string failureStatus)
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, $"retry-{failureStatus}.db"));
        using var settings = new SettingsStore(Path.Combine(_dir, $"settings-{failureStatus}.db"));
        settings.Open();
        using var capsStore = new CapResolverStore(Path.Combine(_dir, $"caps-{failureStatus}.db"));
        capsStore.Open();
        var capApply = new CapApplyService(settings, capsStore, journal);

        var now = T0;
        var capsDebouncer = new Debouncer(() => now, journal);
        var optionDebouncers = new Dictionary<string, Debouncer>(StringComparer.Ordinal);
        var appliedCaps = new Dictionary<string, long>(StringComparer.Ordinal);
        const string option = "max-overall-download-limit";
        const long candidate = 1048576L;

        var succeed = false;
        var applyAttempts = 0;

        SettingApplyReceipt RunApply()
        {
            applyAttempts++;
            if (succeed)
            {
                return capApply.Apply(option, candidate, "resolver", now, (_, _) => true, _ => candidate.ToString());
            }

            return failureStatus switch
            {
                "refused" => capApply.Apply(option, candidate, "resolver", now,
                    (_, _) => true, _ => candidate.ToString(), level: TorrentAutonomyLevel.AdviseOnly),
                "deferred" => SettingApplyReceipt.Deferred(option, candidate.ToString(), "new_downloads_only", now),
                "engine_error" => capApply.Apply(option, candidate, "resolver", now,
                    (_, _) => false, _ => null),
                "drift_detected" => capApply.Apply(option, candidate, "resolver", now,
                    (_, _) => true, _ => "0"),
                _ => throw new InvalidOperationException(failureStatus)
            };
        }

        // First 5s stability window: hold at t=0..4, fire at t=5 -> fails.
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply));
        now = now.AddSeconds(4);
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply));

        now = now.AddSeconds(1); // t=5
        var firstReceipt = SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply);
        Assert.NotNull(firstReceipt);
        Assert.Equal(failureStatus, firstReceipt!.Status);
        Assert.Equal(1, applyAttempts);
        Assert.Equal(0L, capsDebouncer.GetLastApplied(option));
        Assert.Null(capsStore.GetLastApplied(option));

        // 1s later: engine recovers; driver must hold for a new 5s stability window, then retry and succeed.
        succeed = true;
        now = now.AddSeconds(1); // t=6
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply));
        Assert.Equal(1, applyAttempts);

        now = now.AddSeconds(4); // t=10 (< 5s since t=6)
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply));
        Assert.Equal(1, applyAttempts);

        now = now.AddSeconds(1); // t=11 (5s stability after failure)
        var retryReceipt = SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply);
        Assert.NotNull(retryReceipt);
        Assert.Equal("applied", retryReceipt!.Status);
        Assert.Equal(2, applyAttempts);
        Assert.Equal(candidate, capsDebouncer.GetLastApplied(option));
        Assert.Equal(candidate, capsStore.GetLastApplied(option));

        // Subsequent ticks with same candidate are suppressed (debouncer marked applied).
        now = now.AddSeconds(10);
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, candidate, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, RunApply));
        Assert.Equal(2, applyAttempts);
    }

    [SkippableFact]
    public void SettingsService_ApplyResolvedCapWithDebouncer_MarksAppliedOnNormalizedReceipt_AndRetriesUnappliedZero()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "normalized-and-zero.db"));
        var now = T0;
        var capsDebouncer = new Debouncer(() => now, journal);
        var optionDebouncers = new Dictionary<string, Debouncer>(StringComparer.Ordinal);
        var appliedCaps = new Dictionary<string, long>(StringComparer.Ordinal);
        const string option = "max-overall-upload-limit";

        // Initial 0 candidate fails with engine_error before engine is ready -> must retry after stability.
        var attempts = 0;
        var engineReady = false;
        SettingApplyReceipt ApplyZero()
        {
            attempts++;
            return engineReady
                ? SettingApplyReceipt.Applied(option, "0", "0", 1, now, normalized: false)
                : new SettingApplyReceipt(option, "0", null, "engine_error", "engine unavailable", now);
        }

        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, 0, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyZero));
        now = now.AddSeconds(5);
        var r1 = SettingsService.ApplyResolvedCapWithDebouncer(
            option, 0, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyZero);
        Assert.Equal("engine_error", r1!.Status);
        Assert.False(appliedCaps.ContainsKey(option));

        engineReady = true;
        now = now.AddSeconds(1);
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, 0, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyZero));
        now = now.AddSeconds(5);
        var r2 = SettingsService.ApplyResolvedCapWithDebouncer(
            option, 0, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyZero);
        Assert.Equal("applied", r2!.Status);
        Assert.Equal(2, attempts);
        Assert.Equal(0L, appliedCaps[option]);

        // Candidate 51200 succeeds with applied_normalized -> marks applied and suppresses duplicates.
        var normAttempts = 0;
        SettingApplyReceipt ApplyNormalized()
        {
            normAttempts++;
            return SettingApplyReceipt.Applied(option, "51200", "50K", 1, now, normalized: true);
        }

        now = now.AddSeconds(1);
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, 51200, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyNormalized));
        now = now.AddSeconds(5);
        var r3 = SettingsService.ApplyResolvedCapWithDebouncer(
            option, 51200, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyNormalized);
        Assert.Equal("applied_normalized", r3!.Status);
        Assert.Equal(51200L, capsDebouncer.GetLastApplied(option));
        Assert.Equal(1, normAttempts);

        now = now.AddSeconds(10);
        Assert.Null(SettingsService.ApplyResolvedCapWithDebouncer(
            option, 51200, capsDebouncer, optionDebouncers, appliedCaps, () => now, journal, ApplyNormalized));
        Assert.Equal(1, normAttempts);
    }

    private static string ExtractMethodBlock(string source, string signatureStart)
    {
        var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
        Assert.True(start >= 0, "Method signature not found: " + signatureStart);

        var braceStart = source.IndexOf('{', start);
        Assert.True(braceStart >= 0, "Method opening brace not found: " + signatureStart);

        var depth = 0;
        for (var i = braceStart; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source.Substring(start, i - start + 1);
            }
        }
        throw new InvalidOperationException("Unbalanced braces for method: " + signatureStart);
    }

    private static string ReadRepoFile(params string[] parts)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
            {
                var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
                if (File.Exists(candidate)) return File.ReadAllText(candidate);
            }
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
