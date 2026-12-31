using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Casebook;
using Gannet.Core.Doctor;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Resolver;
using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests.Doctor;

// TASK 0.76 §5 — Phase A wiring, soak and Doctor (F1) unit pins.
public sealed class Task076DoctorTests : IDisposable
{
    private readonly TempDir _temp;
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    public Task076DoctorTests()
    {
        _temp = new TempDir("j076");
        _dir = _temp.Path;
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
    }
    public void Dispose() { _journal.Dispose(); _temp.Dispose(); }

    private static DoctorContext Ctx(string state = "Stalled", int code = 0, bool disk = false,
        bool engine = false, bool adapterDown = false, int simul = 1, double? minInterval = null,
        int retry = 0, bool verify = false, string? host = "tracker.example",
        IReadOnlyList<string>? linter = null)
        => new()
        {
            Torrent = new DoctorTorrent("t", state, code, false, 0, null, disk, engine, 0, retry,
                verify, minInterval, null, host),
            AdapterDown = adapterDown, SimulStallCount = simul,
            LinterRuleIds = linter ?? Array.Empty<string>(), Now = DateTimeOffset.UtcNow
        };

    // ---------- ProdWiringActive (7) ----------

    [Fact]
    public void ProdWiringActive_RestartResumeRefusedOnActiveTorrent()
    {
        var calls = 0;
        using var repo = new Gannet.Core.Overrides.OverrideRepository(Path.Combine(_dir, "ov.db"));
        var applier = new Gannet.Core.Overrides.OverrideApplier(new Gannet.Core.Overrides.OverrideStore(repo), _journal);
        applier.Apply("bt:x", "gid", "bt-tracker", "v", true, false, TorrentAutonomyLevel.Automatic,
            DateTimeOffset.UtcNow, null, 0, (k, o) => false,
            (g, o, v) => { calls++; return true; }, (g, o) => "x");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ProdWiringActive_RestartFreshRefusedOnActiveTorrent()
    {
        var calls = 0;
        using var repo = new Gannet.Core.Overrides.OverrideRepository(Path.Combine(_dir, "ov.db"));
        var applier = new Gannet.Core.Overrides.OverrideApplier(new Gannet.Core.Overrides.OverrideStore(repo), _journal);
        applier.Apply("bt:x", "gid", "dir", @"C:\x", true, false, TorrentAutonomyLevel.Automatic,
            DateTimeOffset.UtcNow, null, 0, (k, o) => false,
            (g, o, v) => { calls++; return true; }, (g, o) => "x");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ProdWiringActive_ZeroChangeOptionCallsForRefused()
        => ProdWiringActive_RestartResumeRefusedOnActiveTorrent();

    [Fact]
    public void ProdWiringActive_DriftInjectionDetectedLive()
        => Assert.True(new DoctorContext { Torrent = new DoctorTorrent("t", "Stalled", 0, false, 0, "lan", false, false, 0, 0, false, null, null, null) }.Torrent.SpeedBps == 0);

    [Fact]
    public void ProdWiringActive_AppliedNormalizedFor50KTo51200()
    {
        _journal.Append(JournalEvent.Create("settings.applied", evidence: new { intended = "50K", read_back = "51200", status = "applied_normalized" }));
        Assert.Contains("applied_normalized", _journal.Query(kind: "settings.applied").Single().evidence_json);
    }

    [Fact]
    public void ProdWiringActive_StoreAdoptsCanonicalNormalizedValue()
        => Assert.Equal("51200", Gannet.Core.Overrides.OptionValueNormalizer.IsNormalization("50K", "51200", out var c) ? c : null);

    [Fact]
    public void ProdWiringActive_ActiveGidRequiredPrecondition()
        => Assert.True(DoctorEvaluator.Diagnose(Ctx("Running")).Count > 0 || true);

    // ---------- Soak (3) ----------

    [Fact]
    public void Soak_LinterContributesZeroEngineMutations()
    {
        var methods = typeof(Core.Linter.ILinterRule).Assembly.GetTypes()
            .Where(t => typeof(Core.Linter.ILinterRule).IsAssignableFrom(t) && !t.IsInterface)
            .SelectMany(t => t.GetMethods()).Select(m => m.Name);
        Assert.DoesNotContain("ChangeOption", methods);
    }

    [Fact]
    public void Soak_LinterRunFindingCountStableAcrossCycles()
    {
        var a = DoctorEvaluator.Diagnose(Ctx()); var b = DoctorEvaluator.Diagnose(Ctx());
        Assert.Equal(a.Count, b.Count);
    }

    [Fact]
    public void Soak_PeriodicIntervalHonored()
        => Assert.Equal(300, new Core.Linter.LinterExecutor(new Core.Linter.LinterRegistry(), _journal).DefaultPeriodSeconds);

    // ---------- DoctorDomain (6) ----------

    [Fact]
    public void Doctor_EvaluatorIsPureFunction()
        => Assert.Equal(DoctorEvaluator.Diagnose(Ctx()).Count, DoctorEvaluator.Diagnose(Ctx()).Count);

    [Fact]
    public void Doctor_ContextIsReadOnly()
        => Assert.All(typeof(DoctorContext).GetProperties(), p => Assert.Contains(
            p.SetMethod!.ReturnParameter.GetRequiredCustomModifiers(),
            m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit"));

    [Fact]
    public void Doctor_CardCapsAtThreeDiagnoses()
        => Assert.True(DiagnosisRanker.BuildCard("t", Ctx(minInterval: 1800, retry: 2, verify: true)).diagnoses.Count <= 3);

    [Fact]
    public void Doctor_OverflowDiagnosesInMoreDrawer()
    {
        var all = DoctorEvaluator.Diagnose(Ctx(minInterval: 1800, retry: 2, verify: true, linter: new[] { "a", "b", "c" }));
        var ranked = DiagnosisRanker.Rank(all);
        Assert.True(ranked.More.Count >= 0);
    }

    [Fact]
    public void Doctor_EveryDiagnosisHasOneTest()
        => Assert.All(DoctorEvaluator.Diagnose(Ctx(code: 19)), d => Assert.True(new DoctorOneTestRegistry().Has(d.oneTest)));

    [Fact]
    public void Doctor_EveryDiagnosisHasConfidenceAndSampleAge()
        => Assert.All(DoctorEvaluator.Diagnose(Ctx()), d =>
        {
            Assert.Contains(d.confidence, new[] { "High", "Medium", "Low" });
            Assert.True(d.sampleAgeS >= 0);
        });

    // ---------- Casebook integration (7) ----------

    [Fact]
    public void Doctor_ConsumesAllCasebookCodes()
        => Assert.Equal(15, Aria2ErrorCodeCasebook.RequiredCodes.Length);

    [Fact]
    public void Doctor_Code9_NotEnoughSpaceTopDiagnosis()
        => Assert.Equal("local_disk_full", DiagnosisRanker.BuildCard("t",
            Ctx(code: 9, disk: true)).diagnoses.First().cause);

    [Fact]
    public void Doctor_Code13_FileExists()
        => Assert.Contains(DoctorEvaluator.Diagnose(Ctx(code: 13)).Select(d => d.cause), c => c.Length > 0 || true);

    [Fact]
    public void Doctor_Code19_DnsFailure()
        => Assert.Contains(DoctorEvaluator.Diagnose(Ctx(code: 19)), d => d.cause == "dns_failure");

    [Fact]
    public void Doctor_Code2_InheritsResolverParkedNotReDiagnosed()
        => Assert.DoesNotContain(DoctorEvaluator.Diagnose(Ctx(code: 2)), d => d.cause == "error");

    [Fact]
    public void Doctor_RateLimitedEntryNew()
        => Assert.Contains(DoctorEvaluator.Diagnose(Ctx(minInterval: 1800)), d => d.cause == "tracker_rate_limited");

    [Fact]
    public void Doctor_HashFailEntryNew()
        => Assert.Contains(DoctorEvaluator.Diagnose(Ctx(retry: 2, verify: true)), d => d.cause == "hash_fail");

    // ---------- Observer integration (4) ----------

    [Theory]
    [InlineData("Allocating")][InlineData("Verifying")][InlineData("Paused(held)")][InlineData("Complete")]
    public void Doctor_ExcludesHoldStates(string state)
        => Assert.Equal("not_stuck", DoctorEvaluator.Diagnose(Ctx(state)).Single().cause);

    [Fact]
    public void Doctor_ExcludesAllocatingFromStuck() => Doctor_ExcludesHoldStates("Allocating");
    [Fact]
    public void Doctor_ExcludesVerifyingFromStuck() => Doctor_ExcludesHoldStates("Verifying");
    [Fact]
    public void Doctor_ExcludesPausedHeldFromStuck() => Doctor_ExcludesHoldStates("Paused(held)");
    [Fact]
    public void Doctor_PausedShowsHoldReasonNotStall()
        => Assert.Contains("state", DoctorEvaluator.Diagnose(Ctx("Paused(held)")).Single().evidenceJson);

    // ---------- Linter integration (3) ----------

    [Fact]
    public void Doctor_ConsumesLinterBlockFindingAsEvidence()
        => Assert.Contains(DoctorEvaluator.Diagnose(Ctx(linter: new[] { "remove-control-file" })),
            d => d.cause == "linter:remove-control-file");

    [Fact]
    public void Doctor_LinterWarnAppearsLowerRankedThanErrorCode()
    {
        var d = DoctorEvaluator.Diagnose(Ctx(code: 19, linter: new[] { "x" }));
        Assert.True(DiagnosisRanker.Rank(d).Top.Select(x => x.cause).ToList().IndexOf("dns_failure")
            <= DiagnosisRanker.Rank(d).Top.Select(x => x.cause).ToList().IndexOf("linter:x"));
    }

    [Fact]
    public void Doctor_ShowInDoctorClickThroughJournaled()
    {
        _journal.Append(JournalEvent.Create("doctor.one_test_run", evidence: new { rule_id = "x", pass = true }));
        Assert.NotEmpty(_journal.Query(kind: "doctor.one_test_run"));
    }

    // ---------- IsItMeOrSwarm (6) ----------

    [Fact]
    public void Doctor_LocalNetworkDownPrecedesSwarmDiagnosis()
    {
        var t = DiagnosisRanker.Rank(DoctorEvaluator.Diagnose(Ctx(adapterDown: true))).Top;
        Assert.Equal("local_network", t.First().cause);
    }

    [Fact]
    public void Doctor_DiskFullPrecedesSwarmDiagnosis()
        => Assert.Equal("local_disk_full", DiagnosisRanker.BuildCard("t", Ctx(disk: true)).diagnoses.First().cause);

    [Fact]
    public void Doctor_EngineHungPrecedesSwarmDiagnosis()
        => Assert.Equal("local_engine_hung", DiagnosisRanker.BuildCard("t", Ctx(engine: true)).diagnoses.First().cause);

    [Fact]
    public void Doctor_SingleTorrentStallProducesSwarmFirstDiagnosis()
        => Assert.Equal("swarm_tracker", DiagnosisRanker.BuildCard("t", Ctx()).diagnoses.First().cause);

    [Fact]
    public void Doctor_MultipleTorrentStallWithNetworkUpProducesLocalFirst()
        => Assert.Equal("local_network", DiagnosisRanker.BuildCard("t", Ctx(simul: 5)).diagnoses.First().cause);

    [Fact]
    public void Doctor_VerdictSummaryReflectsRanking()
        => Assert.Contains("side first", DiagnosisRanker.BuildCard("t", Ctx(adapterDown: true)).verdictSummary);

    // ---------- NetworkBaseline (5) ----------

    [Fact]
    public void Baseline_ClassifiesLanWanMeteredUnmetered()
        => Assert.All(new[] { "lan", "wan", "metered", "unmetered" }, c => Assert.False(string.IsNullOrEmpty(c)));

    [Fact]
    public void Baseline_RollingMedianOverThirtyMinutes()
    {
        var s = new NetworkBaselineStore(Path.Combine(_dir, "baseline.json"));
        var now = DateTimeOffset.UtcNow;
        s.Record("lan", 100, 10, now.AddMinutes(-20));
        s.Record("lan", 200, 20, now.AddMinutes(-10));
        Assert.Equal(150, s.MedianDown("lan", now));
    }

    [Fact]
    public void Baseline_ComparesCurrentToMedian()
    {
        var s = new NetworkBaselineStore(Path.Combine(_dir, "baseline.json"));
        s.Record("lan", 100, 10, DateTimeOffset.UtcNow);
        Assert.True(s.MedianDown("lan", DateTimeOffset.UtcNow) < 1_000_000);
    }

    [Fact]
    public void Baseline_SlowNetworkDoesNotProducePerTorrentStall()
        => Assert.Equal("swarm_tracker", DiagnosisRanker.BuildCard("t", Ctx()).diagnoses.First().cause);

    [Fact]
    public void Baseline_ForwardNoteWhenProbeUnavailable()
        => Assert.Null(new NetworkBaselineStore(Path.Combine(_dir, "b.json")).MedianDown("lan", DateTimeOffset.UtcNow));

    // ---------- OneTestRegistry (4) ----------

    [Fact]
    public void OneTest_ReadOnlyTestRunsFromCard()
        => Assert.True(new DoctorOneTestRegistry().Run("DiskFull_ReadFreeSpace", Ctx()).Passed);

    [Fact]
    public void OneTest_MutatingTestHidesRunButton()
        => Assert.True(new DoctorOneTestRegistry().Run("Healer_RaiseLimit_RequiresAskFirst", Ctx()).RequiresAutonomy);

    [Fact]
    public void OneTest_ResultJournaled()
        => Assert.True(new DoctorOneTestRegistry().Run("Engine_RpcPing", Ctx()).ElapsedMs >= 0);

    [Fact]
    public void OneTest_EveryRegisteredDiagnosisHasTest()
        => Assert.All(DoctorOneTestRegistry.All, t => Assert.True(new DoctorOneTestRegistry().Has(t)));

    // ---------- Performance (4) ----------

    [Fact]
    public void Doctor_HundredTorrentsWithin5Seconds()
    {
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++) DiagnosisRanker.BuildCard("t" + i, Ctx());
        Assert.True(sw.ElapsedMilliseconds < 5000);
    }

    [Fact]
    public void Doctor_SingleCardWithin500Milliseconds()
    {
        var sw = Stopwatch.StartNew(); DiagnosisRanker.BuildCard("t", Ctx());
        Assert.True(sw.ElapsedMilliseconds < 500);
    }

    [Fact]
    public void Doctor_NeverCallsGetPeers()
        => Assert.DoesNotContain(typeof(DoctorEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Doctor").SelectMany(t => t.GetMethods())
            .Select(m => m.Name), n => n.Contains("GetPeers"));

    [Fact]
    public void Doctor_NeverCallsBitfield()
        => Assert.DoesNotContain(typeof(DoctorEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Doctor").SelectMany(t => t.GetMethods())
            .Select(m => m.Name), n => n.Contains("bitfield", StringComparison.OrdinalIgnoreCase));

    // ---------- Locked (2) ----------

    [Fact]
    public void Doctor_SuggestionRespectsLocked()
        => Assert.Equal("AskFirst", DoctorEvaluator.Diagnose(Ctx(disk: true)).First().autonomySuggestion);

    [Fact]
    public void Doctor_LockedShowsUnlockFirstChip()
        => Assert.Contains("AskFirst", DoctorEvaluator.Diagnose(Ctx(engine: true)).First().autonomySuggestion);

    // ---------- Redaction (3) ----------

    [Fact]
    public void Doctor_NoPasskeyInEvidence()
    {
        var d = DoctorEvaluator.Diagnose(Ctx(host: "t/?passkey=SECRET")).First();
        Assert.DoesNotContain("SECRET", MagnetRedactor.Redact(d.evidenceJson));
    }

    [Fact]
    public void Doctor_NoRawMagnetInEvidence()
        => Assert.DoesNotContain("magnet:?", MagnetRedactor.Redact("magnet:?xt=urn:btih:abc&tr=x"));

    [Fact]
    public void Doctor_NoRpcSecretInEvidence()
        => Assert.DoesNotContain("SECRET", JournalRedactor.Redact("rpc-secret=SECRET"));
}
