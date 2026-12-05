using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Engine;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Gannet.Core.Rules;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Health;

// TASK 0.86 (F12, §5): the 40 non-integration pins (R-86-01, 03..08, 10, 12,
// 15, 17, 19..25, 27..32, 39..41, 43..54, 56). The 16 FROZEN integration pins
// live in Task086IntegrationTests.cs. HONESTY CORE first: Unknown is never zero
// and the background path never fetches bitfield / issues RPC.
public sealed class Task086HealthTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task086HealthTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "hl086-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private string NewStorePath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
    private string NewJournalPath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db");

    private static HealthConfig Cfg(
        int version = 1, bool master = true,
        double seed = 0.30, double transfer = 0.20, double tracker = 0.20,
        double progress = 0.15, double connection = 0.15,
        int good = 70, int fair = 40, int poor = 15, int staleAfter = 10000)
        => new(version, master, seed, transfer, tracker, progress, connection,
            good, fair, poor, staleAfter);

    private static HealthSnapshot Snap(
        long? seeders = 20, long? connections = 100, long? download = 1024, long? upload = 512,
        long? completed = 50, long? total = 100, string? status = "active", bool? seeder = false,
        TriBool engine = TriBool.True, string torrentId = "t-orion",
        DateTimeOffset? built = null, TimeSpan? maxAge = null,
        DateTimeOffset? seedersAsOf = null, DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? statusAsOf = null, DateTimeOffset? downloadAsOf = null,
        DateTimeOffset? uploadAsOf = null, DateTimeOffset? completedAsOf = null,
        DateTimeOffset? totalAsOf = null, TimeSpan? signalMaxAge = null)
    {
        var b = built ?? T0;
        return HealthSnapshotBuilder.Build(torrentId, b, maxAge ?? HealthSnapshotBuilder.DefaultMaxFactAge,
            seeders, connections, download, upload, completed, total, status, seeder, engine,
            coreAsOf: b, numSeedersAsOf: seedersAsOf ?? b, connectionsAsOf: connectionsAsOf ?? b,
            seederAsOf: b, statusAsOf: statusAsOf ?? b, downloadSpeedAsOf: downloadAsOf ?? b,
            uploadSpeedAsOf: uploadAsOf ?? b, completedLengthAsOf: completedAsOf ?? b,
            totalLengthAsOf: totalAsOf ?? b, signalMaxAge: signalMaxAge);
    }

    private static HealthScoreResult Eval(HealthSnapshot s, HealthConfig? c = null, DateTimeOffset? now = null)
        => HealthEvaluator.Evaluate(s, c ?? Cfg(), now ?? T0);

    private sealed class FakeSource : IHealthSnapshotSource
    {
        public event EventHandler<HealthSnapshot>? SnapshotPublished;
        public void Raise(HealthSnapshot s) => SnapshotPublished?.Invoke(this, s);
    }

    private static bool IsInitOnlySetter(PropertyInfo p)
    {
        var setter = p.SetMethod;
        if (setter is null) return true;
        return setter.ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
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

    private static string GoldenFor(TorrentSettings settings, bool isPrivate)
    {
        var result = TorrentOptionBuilder.Build(settings, isPrivate);
        return string.Join("\n", result.Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
    }

    private static IEnumerable<MethodInfo> HealthMethods() => typeof(HealthEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.Health")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName); // property accessors (get_EngineRunning, ...) are not authored methods

    // ---------- 5.1 Model & snapshot ----------

    // R-86-01
    [SkippableFact] public void Health_Result_RoundTrips()
    {
        var result = Eval(Snap());
        var json = JsonSerializer.Serialize(result);
        var back = JsonSerializer.Deserialize<HealthScoreResult>(json);
        Assert.NotNull(back);
        Assert.Equal(result.TorrentId, back!.TorrentId);
        Assert.Equal(result.Score, back.Score);
        Assert.Equal(result.Band, back.Band);
        Assert.Equal(result.Confidence, back.Confidence);
        Assert.Equal(result.Factors.Count, back.Factors.Count);
        Assert.Equal(result.AsOf, back.AsOf);
        Assert.Equal(result.StaleAfterMs, back.StaleAfterMs);
        Assert.Equal(result.Reason, back.Reason);
        Assert.Equal(result.AgeMs, back.AgeMs);
        Assert.Equal(result.IsStale, back.IsStale);
        Assert.Equal(result.UnknownFactors.Count, back.UnknownFactors.Count);
        Assert.Equal(json, JsonSerializer.Serialize(back));
    }

    // R-86-03
    [SkippableFact] public void Health_EvaluatorPureDeterministic()
    {
        var m = typeof(HealthEvaluator).GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(m);
        var ps = m!.GetParameters();
        Assert.Equal(3, ps.Length); // (snapshot, config, now) — no clock/probe/RPC parameter
        Assert.Equal(typeof(HealthSnapshot), ps[0].ParameterType);
        Assert.Equal(typeof(HealthConfig), ps[1].ParameterType);
        Assert.Equal(typeof(DateTimeOffset), ps[2].ParameterType);

        var s = Snap();
        var before = JsonSerializer.Serialize(s);
        var r1 = Eval(s, Cfg(), T0);
        var r2 = Eval(s, Cfg(), T0);
        Assert.Equal(JsonSerializer.Serialize(r1), JsonSerializer.Serialize(r2));
        Assert.Equal(before, JsonSerializer.Serialize(s)); // no live read / mutation
    }

    // R-86-04
    [SkippableFact] public void Health_PerTorrentScoreProduced()
    {
        var a = Eval(Snap(torrentId: "t-alpha", completed: 90, total: 100));
        var b = Eval(Snap(torrentId: "t-beta", completed: 10, total: 100));
        Assert.Equal("t-alpha", a.TorrentId);
        Assert.Equal("t-beta", b.TorrentId);
        Assert.True(a.HasMeasuredScore);
        Assert.True(b.HasMeasuredScore);
        Assert.NotEqual(a.Score, b.Score); // per-torrent, not a global aggregate
    }

    // R-86-05
    [SkippableFact] public void Health_ScoreClamped()
    {
        var perfect = Eval(Snap(seeders: 100, connections: 100, download: 999999, upload: 999999,
            completed: 100, total: 100, status: "active"));
        Assert.Equal(100, perfect.Score);
        Assert.InRange(perfect.Score, 0, 100);
        var worst = Eval(Snap(seeders: 0, connections: 100, download: -500, upload: -500,
            completed: 500, total: 100, status: "error"));
        Assert.InRange(worst.Score, 0, 100);
        Assert.All(worst.Factors.Where(f => f.IsAvailable),
            f => Assert.InRange(f.NormalizedValue!.Value, 0.0, 1.0));
    }

    // R-86-06
    [SkippableFact] public void Health_FactorBreakdownCarried()
    {
        var r = Eval(Snap());
        Assert.Equal(HealthFactorNames.All.Length, r.Factors.Count);
        Assert.Equal(HealthFactorNames.All, r.Factors.Select(f => f.Name).ToArray());
        var cfg = Cfg();
        Assert.Equal(cfg.SeedWeight, r.Factor(HealthFactorNames.Seed)!.Weight);
        Assert.Equal(cfg.TransferWeight, r.Factor(HealthFactorNames.Transfer)!.Weight);
        Assert.Equal(cfg.TrackerWeight, r.Factor(HealthFactorNames.Tracker)!.Weight);
        Assert.Equal(cfg.ProgressWeight, r.Factor(HealthFactorNames.Progress)!.Weight);
        Assert.Equal(cfg.ConnectionWeight, r.Factor(HealthFactorNames.Connection)!.Weight);
        Assert.Equal(0.0, r.Factor(HealthFactorNames.SwarmAge)!.Weight); // context only
        Assert.All(r.Factors.Where(f => f.IsAvailable), f => Assert.True(f.Contribution >= 0));
    }

    // R-86-07
    [SkippableFact] public void Health_ConfidenceComputed()
    {
        Assert.Equal(Confidence.Partial, Eval(Snap()).Confidence); // tracker + swarm unknown in v1

        var allKnown = Snap() with
        {
            TrackerAnnounce = new SignalSample(SignalHealth.Available, T0, 1),
            SwarmAge = new SignalSample(SignalHealth.Available, T0, 86400)
        };
        Assert.Equal(Confidence.Full, Eval(allKnown).Confidence);

        var none = Snap(seeders: null, connections: null, download: null, upload: null,
            completed: null, total: null, status: null);
        Assert.Equal(Confidence.None, Eval(none).Confidence);
    }

    // R-86-08
    [SkippableFact] public void Health_SnapshotImmutable()
    {
        var snap = Snap();
        var before = JsonSerializer.Serialize(snap);
        Eval(snap, Cfg(), T0);
        Eval(snap, Cfg(), T0.AddHours(1));
        Assert.Equal(before, JsonSerializer.Serialize(snap));
        Assert.All(typeof(HealthSnapshot).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
        Assert.All(typeof(SignalSample).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
        Assert.All(typeof(HealthFactor).GetProperties(), p => Assert.True(IsInitOnlySetter(p)));
    }

    // ---------- 5.2 Factor computation (unit subset) ----------

    // R-86-10 — HONESTY CORE
    [SkippableFact] public void Health_SeedRatioUnknownAtZeroConnections()
    {
        var s = Snap(seeders: 12, connections: 0);
        Assert.Null(s.SeedRatio);
        Assert.False(s.SeedRatioAvailable);
        var r = Eval(s);
        var seed = r.Factor(HealthFactorNames.Seed)!;
        Assert.True(seed.IsUnknown);
        Assert.Null(seed.NormalizedValue); // never 0
        Assert.Equal(0.0, seed.Contribution); // excluded, not silently zeroed
        Assert.Contains(HealthFactorNames.Seed, r.UnknownFactors);
        Assert.NotEqual(Confidence.Full, r.Confidence);
        Assert.Contains(WatchdogStyleDoctor(), c => c.Id == "many_unknown_scores");

        // No divide-by-zero even with both zero.
        Assert.Null(Snap(seeders: 0, connections: 0).SeedRatio);
    }

    private static IReadOnlyList<HealthDoctorCase> WatchdogStyleDoctor() => HealthDoctor.Cases;

    // R-86-12
    [SkippableFact] public void Health_ConnectionHealthFromStatus()
    {
        var active = Eval(Snap(status: "active", connections: 40)).Factor(HealthFactorNames.Connection)!;
        var errored = Eval(Snap(status: "error", connections: 40)).Factor(HealthFactorNames.Connection)!;
        Assert.True(active.IsAvailable);
        Assert.True(errored.IsAvailable);
        Assert.True(active.NormalizedValue > errored.NormalizedValue); // status contributes
        var noStatus = Eval(Snap(status: null, connections: 40)).Factor(HealthFactorNames.Connection)!;
        Assert.True(noStatus.IsUnknown); // missing evidence is Unknown, never zero
        Assert.Null(noStatus.NormalizedValue);
    }

    // R-86-15
    [SkippableFact] public void Health_ProgressUnknownAtZeroTotal()
    {
        var s = Snap(completed: 40, total: 0);
        Assert.Null(s.Progress);
        Assert.False(s.ProgressAvailable);
        var f = Eval(s).Factor(HealthFactorNames.Progress)!;
        Assert.True(f.IsUnknown);
        Assert.Null(f.NormalizedValue);
        Assert.Equal(0.0, f.Contribution);
        Assert.Null(Snap(completed: 0, total: 0).Progress);
    }

    // R-86-17 — COST MODEL CORE
    [SkippableFact] public void Health_NoBackgroundPieceAvailability()
    {
        Assert.DoesNotContain(typeof(HealthSnapshot).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(HealthConfig).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        foreach (var method in new[] { "Build", "Evaluate" })
        {
            var m = method == "Build"
                ? typeof(HealthSnapshotBuilder).GetMethod("Build")!
                : typeof(HealthEvaluator).GetMethod("Evaluate")!;
            Assert.DoesNotContain(m.GetParameters(),
                p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase)
                  || p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase)
                  || p.ParameterType.Name.Contains("Aria2", StringComparison.OrdinalIgnoreCase));
        }
        Assert.True(HealthNarrowKeys.IsForbidden("bitfield"));
        Assert.True(HealthNarrowKeys.IsForbidden("getPeers"));
        Assert.DoesNotContain(HealthNarrowKeys.Consumed, k => HealthNarrowKeys.IsForbidden(k));
        Assert.DoesNotContain(new ObserverPollScheduler().NarrowKeys,
            k => k.Equals("bitfield", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.3 Scoring & bands ----------

    // R-86-19
    [SkippableFact] public void Health_FactorsNormalized()
    {
        var r = Eval(Snap());
        foreach (var f in r.Factors.Where(f => f.IsAvailable))
        {
            Assert.NotNull(f.NormalizedValue);
            Assert.InRange(f.NormalizedValue!.Value, 0.0, 1.0);
        }
        Assert.Equal(0.5, r.Factor(HealthFactorNames.Progress)!.NormalizedValue);
        Assert.Equal(0.2, Eval(Snap(seeders: 6, connections: 100))
            .Factor(HealthFactorNames.Seed)!.NormalizedValue!.Value, 6);
        Assert.True(Eval(Snap(seeders: 60, connections: 100))
            .Factor(HealthFactorNames.Seed)!.NormalizedValue!.Value <= 1.0);
    }

    // R-86-20
    [SkippableFact] public void Health_WeightedSum()
    {
        var cfg = Cfg();
        var r = Eval(Snap(), cfg);
        var weighted = r.Factors.Where(f => f.IsAvailable && f.Weight > 0).ToArray();
        var numerator = weighted.Sum(f => f.Contribution);
        var denominator = weighted.Sum(f => f.Weight);
        var expected = (int)Math.Clamp(Math.Round(numerator / denominator * 100.0,
            MidpointRounding.AwayFromZero), 0, 100);
        Assert.Equal(expected, r.Score);
        Assert.True(denominator < 1.0); // tracker + swarm age excluded => re-weighted
        Assert.Equal(numerator, weighted.Sum(f => f.Weight * f.NormalizedValue!.Value), 9);
    }

    // R-86-21
    [SkippableFact] public void Health_WeightsSumToOne()
    {
        Assert.Equal(1.0, Cfg().WeightSum, 9);
        var store = new HealthStore(NewStorePath());
        Assert.Empty(store.Validate(Cfg()));
        Assert.Contains(store.Validate(Cfg(seed: 0.29)), e => e == "weights_not_sum_one");
        Assert.Contains(store.Validate(Cfg(seed: 0.31)), e => e == "weights_not_sum_one");
        Assert.False(store.TrySave(Cfg(seed: 0.29)));
        var bad = Cfg(seed: 0.29);
        Assert.Equal(Confidence.None, Eval(Snap(), bad).Confidence);
        Assert.Equal("invalid_config", Eval(Snap(), bad).Reason);
        Assert.Equal(0.29, bad.SeedWeight); // never clamped
    }

    // R-86-22
    [SkippableFact] public void Health_BandsDefined()
    {
        Assert.Equal(new[] { "Good", "Fair", "Poor", "Critical" }, Enum.GetNames<HealthBand>());
        Assert.Equal(0, (int)HealthBand.Good);
        Assert.Equal(1, (int)HealthBand.Fair);
        Assert.Equal(2, (int)HealthBand.Poor);
        Assert.Equal(3, (int)HealthBand.Critical);
    }

    // R-86-23
    [SkippableFact] public void Health_BandThresholdsOrdered()
    {
        var cfg = Cfg();
        Assert.True(cfg.PoorThreshold < cfg.FairThreshold && cfg.FairThreshold < cfg.GoodThreshold);
        Assert.Empty(new HealthStore(NewStorePath()).Validate(cfg));
        Assert.Contains(new HealthStore(NewStorePath()).Validate(Cfg(good: 40)),
            e => e == "thresholds_not_strict");
        Assert.Contains(new HealthStore(NewStorePath()).Validate(Cfg(fair: 15)),
            e => e == "thresholds_not_strict");
        Assert.Contains(new HealthStore(NewStorePath()).Validate(Cfg(poor: 70)),
            e => e == "thresholds_not_strict");
    }

    // R-86-24
    [SkippableFact] public void Health_BandMappingDeterministic()
    {
        var cfg = Cfg();
        Assert.Equal(HealthBand.Good, HealthEvaluator.MapBand(70, cfg));
        Assert.Equal(HealthBand.Fair, HealthEvaluator.MapBand(69, cfg));
        Assert.Equal(HealthBand.Fair, HealthEvaluator.MapBand(40, cfg));
        Assert.Equal(HealthBand.Poor, HealthEvaluator.MapBand(39, cfg));
        Assert.Equal(HealthBand.Poor, HealthEvaluator.MapBand(15, cfg));
        Assert.Equal(HealthBand.Critical, HealthEvaluator.MapBand(14, cfg));
        Assert.Equal(HealthBand.Fair, HealthEvaluator.MapBand(55, cfg));
    }

    // R-86-25 — HONESTY CORE
    [SkippableFact] public void Health_UnknownReducesConfidenceNotZeroed()
    {
        var none = Snap(seeders: null, connections: null, download: null, upload: null,
            completed: null, total: null, status: null);
        var r = Eval(none);
        Assert.Equal(Confidence.None, r.Confidence);
        Assert.False(r.HasMeasuredScore);
        Assert.Null(r.DisplayScore);       // badge shows "—", NOT 0
        Assert.Equal("—", r.BandDisplay);
        Assert.Equal(6, r.UnknownFactors.Count);
        Assert.All(r.Factors, f => Assert.Null(f.NormalizedValue));
        Assert.Equal(0.0, r.Score); // raw data field only; never rendered as a measurement

        var partial = Eval(Snap(seeders: null));
        Assert.Equal(Confidence.Partial, partial.Confidence);
        Assert.Contains(HealthFactorNames.Seed, partial.UnknownFactors);
        Assert.True(partial.HasMeasuredScore); // available factors still measured
    }

    // ---------- 5.4 Measurement discipline ----------

    // R-86-27
    [SkippableFact] public void Health_NumSeedersLabelledAmongConnected()
    {
        Assert.Contains("among connected peers", HealthFacts.SeedRatioDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not swarm truth", HealthFacts.SeedRatioDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(typeof(HealthSnapshot).GetProperty("NumSeeders"));
        Assert.Equal(0.2, Snap(seeders: 20, connections: 100).SeedRatio!.Value, 9);
    }

    // R-86-28
    [SkippableFact] public void Health_ScoreLabelledGannetDerivation()
    {
        Assert.Contains("Gannet estimate", HealthFacts.ScoreDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not an aria2 fact", HealthFacts.ScoreDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(Gannet estimate)", HealthBadgeView.LabelText);
        Assert.Equal(HealthBadgeView.LabelText, HealthBadgeView.From(Eval(Snap())).Label);
    }

    // R-86-29
    [SkippableFact] public void Health_AvailabilityNotSwarmTruth()
    {
        Assert.Contains("among observed peers only", HealthFacts.AvailabilityDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not guaranteed swarm coverage", HealthFacts.AvailabilityDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not swarm truth", HealthFacts.SeedRatioDisclosure, StringComparison.OrdinalIgnoreCase);
    }

    // R-86-30
    [SkippableFact] public void Health_EngineActualReadbackLabelled()
    {
        Assert.Contains("read-back, labelled", HealthFacts.ReadbackDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(HealthMethods(), m => m.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
    }

    // R-86-31
    [SkippableFact] public void Health_NoFalsePrecision()
    {
        Assert.Contains("starting weights", HealthFacts.PrecisionDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a ground truth", HealthFacts.PrecisionDisclosure, StringComparison.OrdinalIgnoreCase);
        var text = HealthBadgeView.From(Eval(Snap())).ScoreText!;
        Assert.DoesNotContain(".", text); // integer score, no invented decimals
        Assert.True(int.TryParse(text, out _));
    }

    // R-86-32
    [SkippableFact] public void Health_HonestLimitsSurfaced()
    {
        var text = HealthFacts.HonestLimitsDisclosure;
        Assert.Contains("Tracker health and swarm age are Unknown", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("on-demand only", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No scrape RPC", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no new polling loop", text, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- 5.6 UI view-model pins (data contract from Core) ----------

    // R-86-39
    [SkippableFact] public void HealthPanel_BadgeInList()
    {
        var view = HealthBadgeView.From(Eval(Snap()));
        Assert.Equal(HealthBadgeView.LabelText, view.Label);
        Assert.NotNull(view.ScoreText);
        Assert.NotEqual(HealthBadgeView.UnknownText, view.ScoreText);
        Assert.Contains("Health", view.Label);
    }

    // R-86-40
    [SkippableFact] public void HealthPanel_BadgeBandColor()
    {
        Assert.Equal("good", HealthBadgeView.BandStateFor(HealthBand.Good));
        Assert.Equal("fair", HealthBadgeView.BandStateFor(HealthBand.Fair));
        Assert.Equal("poor", HealthBadgeView.BandStateFor(HealthBand.Poor));
        Assert.Equal("critical", HealthBadgeView.BandStateFor(HealthBand.Critical));
        Assert.Equal("good", HealthBadgeView.From(Eval(Snap(completed: 100, seeders: 100))).BandState);
        Assert.Equal(HealthBadgeView.UnknownText,
            HealthBadgeView.From(Eval(Snap(seeders: null, connections: null, download: null,
                upload: null, completed: null, total: null, status: null))).BandState);
    }

    // R-86-41
    [SkippableFact] public void HealthPanel_InspectorFactorBreakdown()
    {
        var view = HealthBadgeView.From(Eval(Snap()));
        Assert.Equal(HealthFactorNames.All.Length, view.Factors.Count);
        Assert.Equal(HealthFactorNames.All, view.Factors.Select(f => f.Name).ToArray());
        Assert.All(view.Factors, f =>
        {
            Assert.True(f.Weight >= 0);
            Assert.True(f.Contribution >= 0);
        });
        Assert.True(view.Factors.First(f => f.Name == HealthFactorNames.Tracker).IsUnknown);
    }

    // R-86-43
    [SkippableFact] public void HealthPanel_ScoreAgeShown()
    {
        var fresh = HealthBadgeView.From(HealthEvaluator.Evaluate(Snap(), Cfg(), T0.AddSeconds(2)));
        Assert.Contains("ms ago", fresh.AgeText);
        var staleSnap = Snap(built: T0, maxAge: TimeSpan.FromSeconds(1));
        var stale = HealthBadgeView.From(HealthEvaluator.Evaluate(staleSnap, Cfg(), T0.AddSeconds(3)));
        Assert.Equal("stale", stale.AgeText);
        Assert.Equal(HealthBadgeView.UnknownText, stale.ScoreText);
    }

    // R-86-44
    [SkippableFact] public void HealthPanel_ClickThroughLabels()
    {
        var tooltip = HealthBadgeView.From(Eval(Snap())).Tooltip;
        // Badge tooltip carries the score + honest-limits labels; the connected-peer
        // and observed-peer disclosures are carried by the inspector click-through.
        Assert.Contains(HealthFacts.ScoreDisclosure, tooltip);
        Assert.Contains(HealthFacts.HonestLimitsDisclosure, tooltip);
        Assert.Contains("among connected peers", HealthFacts.SeedRatioDisclosure);
        Assert.Contains("among observed peers", HealthFacts.AvailabilityDisclosure);
    }

    // R-86-45
    [SkippableFact] public void HealthPanel_MasterToggle()
    {
        Assert.True(HealthConfig.Default.MasterEnabled);
        var off = Cfg(master: false);
        Assert.True(off.IsValid); // toggling does not invalidate the config
        Assert.False(off.MasterEnabled);
        Assert.Equal(Confidence.None, Eval(Snap(), off).Confidence); // evaluator inert when off
        Assert.Equal("master_off", Eval(Snap(), off).Reason);
    }

    // ---------- 5.7 Doctor / journal / redaction / guards ----------

    // R-86-46
    [SkippableFact] public void Health_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.Equal(6, HealthDoctor.Cases.Count);
        foreach (var c in HealthDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Test), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.AutonomyDefault), c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Summary), c.Id);
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
        foreach (var id in new[] { "many_unknown_scores", "persistent_stale_snapshots",
            "tracker_health_unavailable", "health_disabled_while_expected",
            "invalid_config_store", "newer_store_version" })
            Assert.Contains(HealthDoctor.Cases, c => c.Id == id);
    }

    // R-86-47
    [SkippableFact] public void Health_JournalEventsRequiredFields()
    {
        var result = Eval(Snap());
        var ev = HealthJournal.Create("health.score_changed", result,
            factor: HealthFactorNames.Seed, reason: "seed changed");
        Assert.NotEmpty(ev.event_id);
        Assert.Equal(result.TorrentId, ev.torrent_id);
        Assert.Equal("health.score_changed", ev.kind);
        foreach (var field in new[] { "ts", "event", "torrent_id", "score", "band",
            "confidence", "factor", "reason", "snapshot_age_ms" })
            Assert.Contains(field, ev.evidence_json);

        using var journal = new TorrentJournal(NewJournalPath());
        Assert.True(journal.Append(ev));
        Assert.Equal("health.score_changed",
            Assert.Single(journal.Query(kind: "health.score_changed")).kind);
        Assert.Equal(7, HealthJournalKinds.All.Length);
        Assert.All(HealthJournalKinds.All, k => Assert.True(HealthJournalKinds.IsHealthKind(k)));
    }

    // R-86-48
    [SkippableFact] public void Health_JournalChangeOnlyNoFlood()
    {
        var source = new FakeSource();
        using var journal = new TorrentJournal(NewJournalPath());
        using var service = new HealthService(source, Cfg(), () => T0, journal);
        for (var i = 0; i < 200; i++) source.Raise(Snap());
        Assert.Equal(200, service.EvaluationCount);
        Assert.Equal(1, service.JournalEmissionCount); // first evaluation only
        Assert.Equal(1, journal.Count()); // idempotency dedup, no per-eval flood

        var result = Eval(Snap());
        var ev = HealthJournal.Create("health.factor_unknown", result);
        for (var i = 0; i < 100; i++) journal.Append(ev); // same idempotency key
        Assert.Equal(1, journal.Count());
    }

    // R-86-49
    [SkippableFact] public void Health_JournalRedactionZeroHits()
    {
        const string hostile = "magnet:?xt=urn:btih:ABCDEF&dn=secret&passkey=SUPERSECRETKEY123";
        var ev = HealthJournal.Create("health.score_changed", Eval(Snap()), reason: hostile);
        using var journal = new TorrentJournal(NewJournalPath());
        Assert.True(journal.Append(ev));
        var stored = Assert.Single(journal.Query(kind: "health.score_changed"));
        Assert.DoesNotContain("SUPERSECRETKEY123", stored.evidence_json);
        Assert.DoesNotContain("passkey=SUPERSECRETKEY123", stored.evidence_json);
        Assert.DoesNotContain("SUPERSECRETKEY123", stored.idempotency_key ?? "");
        Assert.DoesNotContain("SUPERSECRETKEY123", JournalRedactor.Redact(hostile));
    }

    // R-86-50
    [SkippableFact] public void Health_Guards_At01GoldenMapsByteEqual()
    {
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

    // R-86-51
    [SkippableFact] public void Health_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains("follow-torrent=mem", GoldenFor(new TorrentSettings(), isPrivate: false).Split('\n'));
    }

    // R-86-52
    [SkippableFact] public void Health_NoHoldReasonsNoLaneNoPerTorrentWrites()
    {
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Equal(0, (int)TorrentHoldReason.None);
        Assert.Equal(7, (int)TorrentHoldReason.ResourceBudgetHold);
        Assert.Equal(13, (int)TorrentHoldReason.GateCooldown);
        Assert.Empty(typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
        foreach (var p in typeof(HealthSnapshot).GetProperties())
            Assert.True(IsInitOnlySetter(p));
    }

    // R-86-53
    [SkippableFact] public void Health_Guards_At13NoAutomationIdRebound()
    {
        var legendPath = Path.Combine(FindRepoRoot(), "docs", "engineering", "FEATURE-ID-LEGEND.md");
        if (!File.Exists(legendPath)) throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: docs/engineering/FEATURE-ID-LEGEND.md");
        var legend = File.ReadAllText(legendPath);
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("F12", legend);
        Assert.Contains("PANEL-HEALTH", legend);
        Assert.Empty(typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health")
            .SelectMany(t => t.GetProperties())
            .Where(p => p.Name.Contains("AutomationId", StringComparison.OrdinalIgnoreCase)));
    }

    // R-86-54
    [SkippableFact] public void Health_NoPayloadDeletionNoTorrentActions()
    {
        var payload = Path.Combine(_dir, "payload.bin");
        var original = new byte[] { 9, 8, 7, 6, 5 };
        File.WriteAllBytes(payload, original);
        Eval(Snap(seeders: 900));
        Assert.True(File.Exists(payload));
        Assert.Equal(original, File.ReadAllBytes(payload));
        Assert.DoesNotContain(HealthMethods(), m => Regex.IsMatch(m.Name,
            @"\b(Pause|Resume|Delete|Remove|Force|Stop)\b", RegexOptions.IgnoreCase));
    }

    // R-86-56
    [SkippableFact] public void Health_ScoreNeverWrittenBackToEngine()
    {
        Assert.Contains("never persisted or written back", HealthFacts.NoWriteBackDisclosure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(HealthMethods(), m => Regex.IsMatch(m.Name,
            @"\b(SetOption|ChangeOption|WriteOption|Persist|Upload|Store)\b", RegexOptions.IgnoreCase));
        Assert.DoesNotContain(typeof(HealthStore).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name), n => n.Contains("Result", StringComparison.OrdinalIgnoreCase));
        var constants = typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health")
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => f.GetRawConstantValue() as string ?? "");
        foreach (var option in new[] { "max-concurrent-downloads", "bt-max-peers",
            "max-overall-download-limit", "max-overall-upload-limit" })
            Assert.DoesNotContain(constants, c => c.Contains(option, StringComparison.OrdinalIgnoreCase));
    }
}
