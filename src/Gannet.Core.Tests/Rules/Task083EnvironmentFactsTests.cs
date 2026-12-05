using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Rules;
using Xunit;

namespace Gannet.Core.Tests.Rules;

// TASK 0.83 (F18 / SLICE 5): tests for the 4 appended environmental trigger facts
// (AdapterType, Metered, OnBattery, ForegroundApp), backward-compatible numeric
// enum serialization, and preservation of the original 16 facts.
public sealed class Task083EnvironmentFactsTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task083EnvironmentFactsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rules083-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void AdapterType_EqWifi_FiresOnWifi_AndNotOnEthernetOrUnknown()
    {
        var ruleset = SingleRule("wifi-pause", RuleAction.Pause,
            new RulePredicate(RuleFact.AdapterType, RuleOp.Eq, "wifi"));

        var wifi = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, AdapterType: "wifi")),
            ruleset, T0);
        Assert.Equal("wifi-pause", Assert.Single(wifi.Decisions).RuleId);
        Assert.Equal(RuleAction.Pause, wifi.Decisions[0].Action);
        Assert.Equal("wifi", wifi.Decisions[0].FactValues["adapterType"]);

        var ethernet = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, AdapterType: "ethernet")),
            ruleset, T0);
        Assert.Null(Assert.Single(ethernet.Decisions).RuleId);
        Assert.Equal("no_match", ethernet.Decisions[0].Reason);

        var unknown = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, AdapterType: null)),
            ruleset, T0);
        Assert.Null(Assert.Single(unknown.Decisions).RuleId);
        Assert.Equal("unknown_fact", unknown.Decisions[0].Reason);
        Assert.Equal("(unknown)", unknown.Decisions[0].FactValues["adapterType"]);
    }

    [Fact]
    public void Metered_EqTrue_FiresOnlyOnTrue_UnknownNeverFires()
    {
        var ruleset = SingleRule("metered-pause", RuleAction.Pause,
            new RulePredicate(RuleFact.Metered, RuleOp.Eq, "true"));

        var onTrue = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, Metered: TriBool.True)),
            ruleset, T0);
        Assert.Equal("metered-pause", Assert.Single(onTrue.Decisions).RuleId);
        Assert.Equal("True", onTrue.Decisions[0].FactValues["metered"]);

        var onFalse = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, Metered: TriBool.False)),
            ruleset, T0);
        Assert.Null(Assert.Single(onFalse.Decisions).RuleId);
        Assert.Equal("no_match", onFalse.Decisions[0].Reason);

        var onUnknown = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, Metered: TriBool.Unknown)),
            ruleset, T0);
        Assert.Null(Assert.Single(onUnknown.Decisions).RuleId);
        Assert.Equal("unknown_fact", onUnknown.Decisions[0].Reason);
        Assert.Equal("Unknown", onUnknown.Decisions[0].FactValues["metered"]);
    }

    [Fact]
    public void OnBattery_EqTrue_FiresOnlyOnTrue_UnknownNeverFires()
    {
        var ruleset = SingleRule("battery-pause", RuleAction.Pause,
            new RulePredicate(RuleFact.OnBattery, RuleOp.Eq, "true"));

        var onBattery = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, OnBattery: TriBool.True)),
            ruleset, T0);
        Assert.Equal("battery-pause", Assert.Single(onBattery.Decisions).RuleId);
        Assert.Equal("True", onBattery.Decisions[0].FactValues["onBattery"]);

        var onAc = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, OnBattery: TriBool.False)),
            ruleset, T0);
        Assert.Null(Assert.Single(onAc.Decisions).RuleId);
        Assert.Equal("no_match", onAc.Decisions[0].Reason);

        var onUnknown = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, OnBattery: TriBool.Unknown)),
            ruleset, T0);
        Assert.Null(Assert.Single(onUnknown.Decisions).RuleId);
        Assert.Equal("unknown_fact", onUnknown.Decisions[0].Reason);
        Assert.Equal("Unknown", onUnknown.Decisions[0].FactValues["onBattery"]);
    }

    [Fact]
    public void ForegroundApp_EqZoom_IsCaseInsensitive_AndNullIsUnknown()
    {
        var ruleset = SingleRule("zoom-throttle", RuleAction.Pause,
            new RulePredicate(RuleFact.ForegroundApp, RuleOp.Eq, "zoom"));

        var matched = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, ForegroundApp: "Zoom")),
            ruleset, T0);
        Assert.Equal("zoom-throttle", Assert.Single(matched.Decisions).RuleId);
        Assert.Equal("Zoom", matched.Decisions[0].FactValues["foregroundApp"]);

        var other = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, ForegroundApp: "notepad")),
            ruleset, T0);
        Assert.Null(Assert.Single(other.Decisions).RuleId);
        Assert.Equal("no_match", other.Decisions[0].Reason);

        var unknown = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True, ForegroundApp: null)),
            ruleset, T0);
        Assert.Null(Assert.Single(unknown.Decisions).RuleId);
        Assert.Equal("unknown_fact", unknown.Decisions[0].Reason);
        Assert.Equal("(unknown)", unknown.Decisions[0].FactValues["foregroundApp"]);
    }

    [Fact]
    public void OriginalSixteenFacts_StillEvaluateAndKeepNumericOrdinals()
    {
        Assert.Equal(0, (int)RuleFact.Status);
        Assert.Equal(15, (int)RuleFact.EngineRunning);
        Assert.Equal(16, (int)RuleFact.AdapterType);
        Assert.Equal(17, (int)RuleFact.Metered);
        Assert.Equal(18, (int)RuleFact.OnBattery);
        Assert.Equal(19, (int)RuleFact.ForegroundApp);

        var ruleset = new Ruleset(1, true, false, new[]
        {
            new Rule("all16", "all16", true, 0, new RuleScope(),
                RuleWhen.All(
                    new RulePredicate(RuleFact.Status, RuleOp.Eq, "active"),
                    new RulePredicate(RuleFact.IsSeeder, RuleOp.Eq, "false"),
                    new RulePredicate(RuleFact.DownloadSpeed, RuleOp.Gt, "100"),
                    new RulePredicate(RuleFact.UploadSpeed, RuleOp.Ge, "50"),
                    new RulePredicate(RuleFact.ProgressPercent, RuleOp.Lt, "90"),
                    new RulePredicate(RuleFact.Ratio, RuleOp.Ge, "0.5"),
                    new RulePredicate(RuleFact.NumSeeders, RuleOp.Ge, "3"),
                    new RulePredicate(RuleFact.NumConnections, RuleOp.Gt, "2"),
                    new RulePredicate(RuleFact.ErrorCode, RuleOp.Eq, "0"),
                    new RulePredicate(RuleFact.IsPrivate, RuleOp.Eq, "false"),
                    new RulePredicate(RuleFact.Lane, RuleOp.Eq, "default"),
                    new RulePredicate(RuleFact.HoldReason, RuleOp.Eq, "None")),
                new RuleThen(RuleAction.Pause)),
        });

        var envRule = SingleRule("env4", RuleAction.Resume,
            new RulePredicate(RuleFact.ActiveCount, RuleOp.Eq, "1"),
            new RulePredicate(RuleFact.TotalDownloadSpeed, RuleOp.Ge, "500"),
            new RulePredicate(RuleFact.TotalUploadSpeed, RuleOp.Ge, "100"),
            new RulePredicate(RuleFact.EngineRunning, RuleOp.Eq, "true"));

        var t = new TorrentFactSnapshot(
            TorrentId: "g1", Status: "active", DerivedLifecycle: null, IsSeeder: TriBool.False,
            DownloadSpeedKnown: TriBool.True, DownloadSpeed: 500,
            UploadSpeedKnown: TriBool.True, UploadSpeed: 100,
            ProgressKnown: TriBool.True, ProgressPercent: 45.0,
            RatioKnown: TriBool.True, Ratio: 1.0,
            NumSeedersKnown: TriBool.True, NumSeeders: 5,
            NumConnectionsKnown: TriBool.True, NumConnections: 4,
            ErrorCodeKnown: TriBool.True, ErrorCode: 0,
            IsPrivate: TriBool.False, LaneId: "default",
            HoldReasonKnown: TriBool.True, HoldReason: TorrentHoldReason.None,
            CoreAsOf: T0, RatioAsOf: T0, PrivacyAsOf: T0, LaneAsOf: T0, HoldReasonAsOf: T0);

        var snap = new RuleSnapshot(
            ImmutableArray.Create(t),
            new EnvironmentFactSnapshot(1, 500, 100, TriBool.True),
            T0,
            TimeSpan.FromSeconds(10));

        var r1 = RuleEvaluator.Evaluate(snap, ruleset, T0);
        Assert.Equal("all16", Assert.Single(r1.Decisions).RuleId);

        var r2 = RuleEvaluator.Evaluate(snap, envRule, T0);
        Assert.Equal("env4", Assert.Single(r2.Decisions).RuleId);
    }

    [Fact]
    public void LegacyNumericRuleJson_FromBeforeEnumAppend_StillLoadsAndEvaluates()
    {
        var path = Path.Combine(_dir, "rules.json");
        const string legacyJson = """
        {
          "Version": 1,
          "MasterEnabled": true,
          "DryRun": false,
          "Rules": [
            {
              "Id": "legacy-1",
              "Name": "Legacy numeric rule",
              "Enabled": true,
              "Order": 0,
              "Scope": { "ApplyToAll": true },
              "When": {
                "Mode": 0,
                "Predicates": [
                  { "Fact": 0, "Op": 0, "Value": "active" },
                  { "Fact": 15, "Op": 0, "Value": "true" }
                ]
              },
              "Then": { "Action": 0, "Parameters": {} },
              "Autonomy": 2
            }
          ]
        }
        """;
        File.WriteAllText(path, legacyJson);

        var store = new RuleStore(path);
        var loaded = store.Load();
        Assert.True(loaded.MasterEnabled);
        var rule = Assert.Single(loaded.Rules);
        Assert.Equal("legacy-1", rule.Id);
        Assert.Equal(RuleFact.Status, rule.When.Predicates[0].Fact);
        Assert.Equal(RuleFact.EngineRunning, rule.When.Predicates[1].Fact);

        var eval = RuleEvaluator.Evaluate(
            SnapWithEnv(new EnvironmentFactSnapshot(1, 0, 0, TriBool.True)),
            loaded, T0);
        Assert.Equal("legacy-1", Assert.Single(eval.Decisions).RuleId);
    }

    private static Ruleset SingleRule(string id, RuleAction action, params RulePredicate[] predicates)
        => new(1, true, false, new[]
        {
            new Rule(id, id, true, 0, new RuleScope(),
                RuleWhen.All(predicates),
                new RuleThen(action))
        });

    private static RuleSnapshot SnapWithEnv(EnvironmentFactSnapshot env)
    {
        var t = new TorrentFactSnapshot(
            TorrentId: "t1", Status: "active", DerivedLifecycle: null, IsSeeder: TriBool.False,
            DownloadSpeedKnown: TriBool.True, DownloadSpeed: 100,
            UploadSpeedKnown: TriBool.True, UploadSpeed: 50,
            ProgressKnown: TriBool.True, ProgressPercent: 50.0,
            RatioKnown: TriBool.Unknown, Ratio: 0.0,
            NumSeedersKnown: TriBool.True, NumSeeders: 5,
            NumConnectionsKnown: TriBool.True, NumConnections: 5,
            ErrorCodeKnown: TriBool.Unknown, ErrorCode: 0,
            IsPrivate: TriBool.False, LaneId: null,
            HoldReasonKnown: TriBool.Unknown, HoldReason: default,
            CoreAsOf: T0, RatioAsOf: T0, PrivacyAsOf: T0, LaneAsOf: T0, HoldReasonAsOf: T0);
        return new RuleSnapshot(ImmutableArray.Create(t), env, T0, TimeSpan.FromSeconds(10));
    }
}
