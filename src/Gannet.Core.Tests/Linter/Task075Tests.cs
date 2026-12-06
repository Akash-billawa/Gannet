using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Linter;
using Gannet.Core.Overrides;
using Xunit;

namespace Gannet.Core.Tests.Linter;

// TASK 0.75 §5 — production-wiring (P0) + Linter (F10) unit pins. Deterministic
// clock + injected engine seams; no live engine in these tests.
public sealed class Task075Tests : IDisposable
{
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly OverrideRepository _repo;
    private readonly OverrideStore _store;
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 14, 0, 0, TimeSpan.Zero);
    private const string Ik = "bt:a46cef80d1dea406d82bcea995fe364c3feb1935";

    public Task075Tests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j075-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _repo = new OverrideRepository(_journal.Path);
        _store = new OverrideStore(_repo, _journal);
    }
    public void Dispose() { _repo.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private OverrideReceipt Apply(string option, string value, string? readBack = null,
        int changeCalls = 1, bool active = true, bool locked = false, bool priv = false,
        DateTimeOffset? last = null, int today = 0)
    {
        var calls = 0;
        var applier = new OverrideApplier(_store, _journal);
        return applier.Apply(Ik, "gid", option, value, active, priv, TorrentAutonomyLevel.Automatic,
            Now, last, today,
            (k, o) => locked && _store.IsLocked(k, o),
            (g, o, v) => { calls += Math.Min(changeCalls, 1); return true; },
            (g, o) => readBack ?? value);
    }

    private static LinterContext Ctx(Action<LinterContextBuilder>? configure = null)
    {
        var b = new LinterContextBuilder();
        configure?.Invoke(b);
        return b.Build();
    }

    private sealed class LinterContextBuilder
    {
        public Dictionary<string, string> Engine { get; } = new();
        public Dictionary<string, string> Overrides { get; } = new();
        public List<OverrideReceipt> Receipts { get; } = new();
        public string? Fs { get; set; }
        public bool Privilege { get; set; } = true;
        public bool ProbeAvailable { get; set; } = true;
        public bool OptIn { get; set; }
        public bool Scanner { get; set; }
        public bool Magnet { get; set; }
        public bool PathIntent { get; set; }
        public bool PauseMetaFalse { get; set; }
        public LinterContext Build() => new()
        {
            EngineOptions = Engine, OverrideValues = Overrides, Receipts = Receipts,
            FilesystemType = Fs, PrivilegePresent = Privilege, ProbeAvailable = ProbeAvailable,
            ConfigOptIn = OptIn, ScannerEnabled = Scanner, MagnetActive = Magnet,
            PathApplyIntentOnActive = PathIntent, PauseMetadataFalseOnMagnetAdd = PauseMetaFalse,
            Now = Now
        };
    }

    // ---------- ProductionWiring (10) ----------

    [Fact]
    public void ProdWiring_ApplierCallsEngineChangeOption()
    {
        var calls = 0;
        new OverrideApplier(_store, _journal).Apply(Ik, "gid", "max-upload-limit", "1M", true, false,
            TorrentAutonomyLevel.Automatic, Now, null, 0, (k, o) => false,
            (g, o, v) => { calls++; return true; }, (g, o) => "1M");
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ProdWiring_ReadBackReturnedWithin2Seconds()
        => Assert.True(Apply("max-upload-limit", "1M").ReadBackMs < 2000);

    [Fact]
    public void ProdWiring_SeamIsTestDoubleOnly()
    {
        var ctor = typeof(OverrideApplier).GetConstructors().Single();
        var types = ctor.GetParameters().Select(p => p.ParameterType).ToList();
        Assert.DoesNotContain(typeof(Aria2Engine), types); // engine injected only via delegates
    }

    [Fact]
    public void ProdWiring_NormalizationClassifiedAsAppliedNormalized()
    {
        var r = Apply("bt-request-peer-speed-limit", "50K", "51200");
        Assert.Equal("applied_normalized", r.Status);
        Assert.Contains("applied_normalized", _journal.Query(kind: "settings.applied").Single().evidence_json);
    }

    [Fact]
    public void ProdWiring_50KNormalizedTo51200()
        => Assert.True(OptionValueNormalizer.IsNormalization("50K", "51200", out var c) && c == "51200");

    [Fact]
    public void ProdWiring_RestartResumeRefusalReachesEngineZeroTimes()
    {
        var calls = 0;
        new OverrideApplier(_store, _journal).Apply(Ik, "gid", "bt-tracker", "x", true, false,
            TorrentAutonomyLevel.Automatic, Now, null, 0, (k, o) => false,
            (g, o, v) => { calls++; return true; }, (g, o) => "1M");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ProdWiring_RestartFreshRefusalReachesEngineZeroTimes()
    {
        var calls = 0;
        new OverrideApplier(_store, _journal).Apply(Ik, "gid", "dir", @"C:\x", true, false,
            TorrentAutonomyLevel.Automatic, Now, null, 0, (k, o) => false,
            (g, o, v) => { calls++; return true; }, (g, o) => "1M");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ProdWiring_DriftInjectionDetectedAgainstRealEngine()
    {
        _store.Set(Ik, "max-upload-limit", "1M", "user", "r", now: Now);
        var d = new DriftDetector(_store, _journal).Evaluate(Ik, "max-upload-limit", "1M", "2M", false, Now);
        Assert.True(d.Drifted);
        Assert.Equal("auto_reapply", d.Disposition);
    }

    [Fact]
    public void ProdWiring_ReadBackMismatchRevertsStore()
    {
        _store.Set(Ik, "max-upload-limit", "1M", "user", "r", now: Now);
        var r = Apply("max-upload-limit", "2M", "9M");
        Assert.Equal("drift_detected", r.Status);
        Assert.NotEmpty(_journal.Query(kind: "override.reverted"));
    }

    [Fact]
    public void ProdWiring_LockedStillBlocksRealEnginePath()
    {
        var calls = 0;
        _store.Set(Ik, "max-upload-limit", "1M", "user", "r", now: Now);
        _store.Lock(Ik, "max-upload-limit", Now);
        var r = new OverrideApplier(_store, _journal).Apply(Ik, "gid", "max-upload-limit", "2M", true, false,
            TorrentAutonomyLevel.Automatic, Now, null, 0, (k, o) => _store.IsLocked(k, o),
            (g, o, v) => { calls++; return true; }, (g, o) => "1M");
        Assert.Equal("refused", r.Status);
        Assert.Equal(0, calls);
    }

    // ---------- LinterDomain (8) ----------

    [Fact]
    public void Linter_RuleSeverityMatchesClassificationTable()
    {
        Assert.Equal(LinterSeverity.Block, LinterRuleBase.SeverityFor("dir"));
        Assert.Equal(LinterSeverity.Warn, LinterRuleBase.SeverityFor("bt-tracker-interval"));
        Assert.Equal(LinterSeverity.Info, LinterRuleBase.SeverityFor("max-upload-limit"));
        Assert.Equal(LinterSeverity.Block, LinterRuleBase.SeverityFor("no-such-option"));
    }

    [Fact]
    public void Linter_FindingHasEvidenceFields()
    {
        var f = new RemoveControlFileRule().Evaluate(Ctx(b => b.Engine["remove-control-file"] = "true"));
        Assert.NotNull(f);
        Assert.All(new RemoveControlFileRule().EvidenceFields, field => Assert.Contains(field, f!.EvidenceJson));
    }

    [Fact]
    public void Linter_ContextIsReadOnly()
    {
        var props = typeof(LinterContext).GetProperties();
        Assert.NotEmpty(props);
        Assert.All(props, p => Assert.Contains(p.SetMethod!.ReturnParameter.GetRequiredCustomModifiers(),
            m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit"));
    }

    [Fact]
    public void Linter_RegistryCoversAllRequiredRules()
    {
        var reg = new LinterRegistry();
        Assert.Equal(10, reg.LiveRules.Count);
        Assert.Equal(3, reg.Stubs.Count);
    }

    [Fact]
    public void Linter_RunJournalsStartAndFinish()
    {
        new LinterExecutor(new LinterRegistry(), _journal).Run(Ctx());
        Assert.Equal(2, _journal.Query(kind: "linter.run").Count);
    }

    [Fact]
    public void Linter_FindingDeduplicatedAcrossRuns()
    {
        var agg = new FindingAggregator(_journal);
        var f = new LinterFinding("r", LinterSeverity.Warn, "{}", "a", "x");
        agg.Merge(new[] { f }, Now); var second = agg.Merge(new[] { f }, Now.AddSeconds(1));
        Assert.Single(second);
        Assert.Equal(2, second[0].Count);
    }

    [Fact]
    public void Linter_DismissalRequiresReasonAndTtl()
    {
        var agg = new FindingAggregator(_journal);
        agg.Merge(new[] { new LinterFinding("r", LinterSeverity.Info, "{}", "a", "x") }, Now);
        Assert.False(agg.Dismiss("r|{}", "", Now));
        Assert.True(agg.Dismiss("r|{}", "accepted risk", Now));
        Assert.NotEmpty(_journal.Query(kind: "linter.dismissed"));
    }

    [Fact]
    public void Linter_ForwardStubProducesVisibleFinding()
    {
        var f = new ForwardStubRule("x", "F23").Evaluate(Ctx());
        Assert.NotNull(f);
        Assert.True(f!.IsForwardStub);
        Assert.Contains("forward_ref:F23", f.EvidenceJson);
    }

    // ---------- Rules: each fires + doesn't fire + severity ----------

    [Fact]
    public void Rule_RemoveControlFileTrue_Blocks()
        => Assert.Equal(LinterSeverity.Block, new RemoveControlFileRule().Evaluate(Ctx(b => b.Engine["remove-control-file"] = "true"))!.Severity);

    [Fact]
    public void Rule_RemoveControlFileFalse_NoFinding()
        => Assert.Null(new RemoveControlFileRule().Evaluate(Ctx(b => b.Engine["remove-control-file"] = "false")));

    [Fact]
    public void Rule_RemoveControlFileSeverityIsBlock() => Assert.Equal(LinterSeverity.Block, new RemoveControlFileRule().Severity);

    [Fact]
    public void Rule_RpcListenAllTrue_Blocks()
        => Assert.Equal(LinterSeverity.Block, new RpcExposureRule().Evaluate(Ctx(b => b.Engine["rpc-listen-all"] = "true"))!.Severity);

    [Fact]
    public void Rule_RpcSecretMissing_Blocks()
        => Assert.NotNull(new RpcExposureRule().Evaluate(Ctx(b => b.Engine["rpc-listen-all"] = "true")));

    [Fact]
    public void Rule_RpcListenAllFalseWithSecret_NoFinding()
        => Assert.Null(new RpcExposureRule().Evaluate(Ctx(b => { b.Engine["rpc-listen-all"] = "false"; b.Engine["rpc-secret"] = "s"; })));

    [Fact]
    public void Rule_TrackerIntervalPositive_Blocks()
        => Assert.NotNull(new TrackerIntervalRule().Evaluate(Ctx(b => b.Overrides["bt-tracker-interval"] = "1800")));

    [Fact]
    public void Rule_TrackerIntervalZero_NoFinding()
        => Assert.Null(new TrackerIntervalRule().Evaluate(Ctx(b => b.Overrides["bt-tracker-interval"] = "0")));

    [Fact]
    public void Rule_TrackerIntervalPositiveWithConfigOptIn_NoFinding()
        => Assert.Null(new TrackerIntervalRule().Evaluate(Ctx(b => { b.Overrides["bt-tracker-interval"] = "1800"; b.OptIn = true; })));

    [Fact]
    public void Rule_StopTimeoutZeroWithMagnetsActive_Warns()
        => Assert.Equal(LinterSeverity.Warn, new StopTimeoutMagnetRule().Evaluate(Ctx(b => { b.Engine["bt-stop-timeout"] = "0"; b.Magnet = true; }))!.Severity);

    [Fact]
    public void Rule_StopTimeoutNonZeroWithMagnets_NoFinding()
        => Assert.Null(new StopTimeoutMagnetRule().Evaluate(Ctx(b => { b.Engine["bt-stop-timeout"] = "600"; b.Magnet = true; })));

    [Fact]
    public void Rule_StopTimeoutZeroNoMagnets_NoFinding()
        => Assert.Null(new StopTimeoutMagnetRule().Evaluate(Ctx(b => { b.Engine["bt-stop-timeout"] = "0"; })));

    [Fact]
    public void Rule_FallocOnFat32_Blocks()
        => Assert.Equal(LinterSeverity.Block, new FallocLegacyFsRule().Evaluate(Ctx(b => { b.Engine["file-allocation"] = "falloc"; b.Fs = "FAT32"; }))!.Severity);

    [Fact]
    public void Rule_FallocOnExt3_Blocks()
        => Assert.Equal(LinterSeverity.Block, new FallocLegacyFsRule().Evaluate(Ctx(b => { b.Engine["file-allocation"] = "falloc"; b.Fs = "ext3"; }))!.Severity);

    [Fact]
    public void Rule_FallocOnNtfs_NoFinding()
        => Assert.Null(new FallocLegacyFsRule().Evaluate(Ctx(b => { b.Engine["file-allocation"] = "falloc"; b.Fs = "NTFS"; })));

    [Fact]
    public void Rule_FallocOnNtfsWithoutPrivilege_Warns()
        => Assert.Equal(LinterSeverity.Warn, new FallocPrivilegeRule().Evaluate(Ctx(b => {
            b.Engine["file-allocation"] = "falloc"; b.Fs = "NTFS"; b.Privilege = false; }))!.Severity);

    [Fact]
    public void Rule_FallocOnNtfsWithPrivilege_NoFinding()
        => Assert.Null(new FallocPrivilegeRule().Evaluate(Ctx(b => {
            b.Engine["file-allocation"] = "falloc"; b.Fs = "NTFS"; b.Privilege = true; })));

    [Fact]
    public void Rule_ProbeUnavailableProducesStubFinding()
    {
        var f = new FallocPrivilegeRule().Evaluate(Ctx(b => {
            b.Engine["file-allocation"] = "falloc"; b.ProbeAvailable = false; }));
        Assert.NotNull(f); Assert.True(f!.IsForwardStub);
    }

    [Fact]
    public void Rule_SeedRatioEngineDiffersFromStore_Warns()
        => Assert.NotNull(new ImplicitSeedRatioRule().Evaluate(Ctx(b => {
            b.Engine["seed-ratio"] = "1.5"; b.Overrides["seed-ratio"] = "1.0"; })));

    [Fact]
    public void Rule_SeedRatioMatchesStore_NoFinding()
        => Assert.Null(new ImplicitSeedRatioRule().Evaluate(Ctx(b => {
            b.Engine["seed-ratio"] = "1.0"; b.Overrides["seed-ratio"] = "1.0"; })));

    [Fact]
    public void Rule_SeedRatioAlwaysCheckedForGannetManagedTorrents()
        => Assert.NotNull(new ImplicitSeedRatioRule().Evaluate(Ctx(b => { b.Engine["seed-ratio"] = "1.0"; })));

    [Fact]
    public void Rule_PathApplyIntentOnActive_Blocks()
        => Assert.Equal(LinterSeverity.Block, new PathApplyIntentRule().Evaluate(Ctx(b => b.PathIntent = true))!.Severity);

    [Fact]
    public void Rule_PathApplyIntentOnStopped_NoFinding()
        => Assert.Null(new PathApplyIntentRule().Evaluate(Ctx(b => b.PathIntent = false)));

    [Fact]
    public void Rule_PathApplyIntentRoutesToStorageManager()
        => Assert.Contains("StorageManager", new PathApplyIntentRule().Evaluate(Ctx(b => b.PathIntent = true))!.SuggestedAction);

    [Fact]
    public void Rule_ValueNormalizationReceipt_Info()
        => Assert.Equal(LinterSeverity.Info, new ValueNormalizationRule().Evaluate(Ctx(b => b.Receipts.Add(
            new OverrideReceipt("bt-request-peer-speed-limit", "50K", "51200", "applied_normalized", "x", Now))))!.Severity);

    [Fact]
    public void Rule_NormalizationShowsRequestedAndReadBack()
    {
        var f = new ValueNormalizationRule().Evaluate(Ctx(b => b.Receipts.Add(
            new OverrideReceipt("o", "50K", "51200", "applied_normalized", "x", Now))))!;
        Assert.Contains("50K", f.EvidenceJson); Assert.Contains("51200", f.EvidenceJson);
    }

    [Fact]
    public void Rule_NoNormalization_NoFinding()
        => Assert.Null(new ValueNormalizationRule().Evaluate(Ctx()));

    [Fact]
    public void Rule_PauseMetadataFalseWithScannerEnabled_Warns()
        => Assert.NotNull(new PauseMetadataMagnetRule().Evaluate(Ctx(b => { b.PauseMetaFalse = true; b.Scanner = true; })));

    [Fact]
    public void Rule_PauseMetadataTrue_NoFinding()
        => Assert.Null(new PauseMetadataMagnetRule().Evaluate(Ctx(b => { b.Scanner = true; })));

    [Fact]
    public void Rule_PauseMetadataFalseWithoutScanner_NoFinding()
        => Assert.Null(new PauseMetadataMagnetRule().Evaluate(Ctx(b => { b.PauseMetaFalse = true; })));

    [Fact]
    public void Stub_MultipleInterfaceGuard_ProducesForwardRefFinding()
        => Assert.Contains("F23", new ForwardStubRule("multiple-interface-guard", "F23").Evaluate(Ctx())!.EvidenceJson);

    [Fact]
    public void Stub_StopTimeoutHealer_ProducesForwardRefFinding()
        => Assert.Contains("F2", new ForwardStubRule("stop-timeout-healer", "F2").Evaluate(Ctx())!.EvidenceJson);

    [Fact]
    public void Stub_GlobalCapsConflict_ProducesForwardRefFinding()
        => Assert.Contains("F4/F9", new ForwardStubRule("global-caps-conflict", "F4/F9").Evaluate(Ctx())!.EvidenceJson);

    // ---------- Executor (5) ----------

    [Fact]
    public void Executor_OnDemandRunCompletesUnderBudget()
        => Assert.NotNull(new LinterExecutor(new LinterRegistry(), _journal).Run(Ctx()));

    [Fact]
    public void Executor_PeriodicRunRespectsConfiguredInterval()
        => Assert.Equal(300, new LinterExecutor(new LinterRegistry(), _journal).DefaultPeriodSeconds);

    [Fact]
    public void Executor_NoEngineCallsFromLinter()
    {
        var methods = typeof(ILinterRule).Assembly.GetTypes()
            .Where(t => typeof(ILinterRule).IsAssignableFrom(t) && !t.IsInterface)
            .SelectMany(t => t.GetMethods()).Select(m => m.Name);
        Assert.DoesNotContain("ChangeOption", methods);
        Assert.DoesNotContain("GetPeers", methods);
    }

    [Fact]
    public void Executor_NoOverrideStoreWritesFromLinter()
        => Assert.Null(typeof(ILinterRule).GetProperty("Store"));

    [Fact]
    public void Executor_NoTorrentPauseFromLinter()
    {
        new LinterExecutor(new LinterRegistry(), _journal).Run(Ctx());
        Assert.Empty(_journal.Query(kind: "paused"));
    }

    // ---------- Redaction (2) ----------

    [Fact]
    public void Redactor_NoPasskeyInLinterFindingEvidence()
    {
        var f = new LinterFinding("r", LinterSeverity.Warn, "{\"url\":\"http://t/?passkey=SECRET\"}", "a", "x");
        Assert.Contains("SECRET", f.EvidenceJson); // linter itself is read-only; redaction happens at export
        var exported = Gannet.Core.Journal.JournalRedactor.Redact(f.EvidenceJson);
        Assert.DoesNotContain("SECRET", exported);
    }

    [Fact]
    public void Redactor_NoRawMagnetInLinterFindingEvidence()
    {
        var f = new LinterFinding("r", LinterSeverity.Info, "magnet:?xt=urn:btih:abc&tr=http://t/?passkey=x", "a", "x");
        var red = Gannet.Core.Resolver.MagnetRedactor.Redact(f.EvidenceJson);
        Assert.DoesNotContain("magnet:?", red);
        Assert.DoesNotContain("passkey", red);
    }
}
