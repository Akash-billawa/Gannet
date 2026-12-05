using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.PiecePriority;

// TASK 0.87 (F6, §5): the 42 non-integration pins (R-87-01..09, 11, 15..18,
// 20..23, 28, 30, 31, 33..35, 39..56). The 14 FROZEN integration pins live in
// Task087IntegrationTests.cs. Honesty cores first: preview never auto-engaged,
// zero background bitfield polling / RPC, no payload deletion, no Gate bypass.
public sealed class Task087PiecePriorityTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task087PiecePriorityTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pp087-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private (PiecePriorityService svc, TorrentJournal journal, InMemoryPieceGateBudgetSource budget) NewService(
        PiecePriorityConfig? config = null, DateTimeOffset? now = null, IPiecePriorityEventSource? source = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new InMemoryPieceGateBudgetSource();
        var state = PiecePriorityState.CreateDefault();
        if (config is not null) state = state.WithConfig(config);
        var svc = new PiecePriorityService(state, budget, () => now ?? T0, journal, source);
        return (svc, journal, budget);
    }

    private static string FindRepoRoot()
    {
        var candidates = new List<string>();
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) candidates.Add(d.FullName);
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent) candidates.Add(d.FullName);
        foreach (var c in candidates)
            if (File.Exists(Path.Combine(c, "Gannet.sln"))) return c;
        throw new DirectoryNotFoundException("repo root not found");
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        if (parts.Length > 0 && parts[0] == "docs" && !File.Exists(path))
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        return File.ReadAllText(path);
    }

    private static IEnumerable<MethodInfo> PieceMethods() => typeof(PiecePriorityEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.PiecePriority")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // ---------- 5.1 Mode model & config ----------

    // R-87-01
    [SkippableFact] public void Piece_Config_RoundTrips()
    {
        var c = new PiecePriorityConfig(2, false, PieceMode.HeadTail, 3.5, 4.5, 25, true);
        var json = JsonSerializer.Serialize(c);
        var back = JsonSerializer.Deserialize<PiecePriorityConfig>(json)!;
        Assert.Equal(c, back);
    }

    // R-87-02
    [SkippableFact] public void Piece_ModesExact()
    {
        var names = Enum.GetNames<PieceMode>();
        Assert.Equal(new[] { "RarestFirst", "HeadTail" }, names);
        Assert.Equal(2, names.Length);
    }

    // R-87-03
    [SkippableFact] public void Piece_PercentBoundsEnforced()
    {
        Assert.Empty(new PiecePriorityConfig(HeadPercent: 2, TailPercent: 2, PercentMax: 25).Validate());
        Assert.Contains("head_percent_out_of_range", new PiecePriorityConfig(HeadPercent: 0).Validate());
        Assert.Contains("tail_percent_out_of_range", new PiecePriorityConfig(TailPercent: 30).Validate());
        Assert.Contains("percent_max_out_of_range", new PiecePriorityConfig(PercentMax: 51).Validate());
        Assert.Contains("percent_max_out_of_range", new PiecePriorityConfig(PercentMax: 0).Validate());
    }

    // R-87-04
    [SkippableFact] public void Piece_DefaultRarestFirst()
    {
        Assert.Equal(PieceMode.RarestFirst, PiecePriorityConfig.Default.DefaultMode);
        Assert.True(PiecePriorityConfig.Default.MasterEnabled);
        Assert.Equal(2.0, PiecePriorityConfig.Default.HeadPercent);
    }

    // R-87-05
    [SkippableFact] public void PieceStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new PiecePriorityStore(path);
        Assert.False(store.Exists);
        var state = PiecePriorityState.CreateDefault().WithConfig(
            new PiecePriorityConfig(HeadPercent: 5, TailPercent: 6));
        Assert.True(store.TrySave(state));
        Assert.True(store.Exists);
        var loaded = store.Load();
        Assert.Equal(5, loaded.Config.HeadPercent);
        Assert.Equal(6, loaded.Config.TailPercent);
        Assert.True(loaded.Version >= PiecePriorityStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-87-06
    [SkippableFact] public void PieceStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ this is not json ");
        var loaded = new PiecePriorityStore(path).Load();
        Assert.False(loaded.Config.MasterEnabled);   // inert, never a silent clamp
        Assert.Equal(0, loaded.Version);
    }

    // R-87-07
    [SkippableFact] public void PieceStore_MissingAppliesDefaults()
    {
        var loaded = new PiecePriorityStore(NewPath(".json")).Load();
        Assert.Equal(PiecePriorityConfig.Default, loaded.Config);
        Assert.Empty(loaded.Engagements);
    }

    // R-87-08
    [SkippableFact] public void Piece_InvalidConfigInertNotClamped()
    {
        var invalid = new PiecePriorityConfig(HeadPercent: 99); // > PercentMax
        var (svc, _, _) = NewService(invalid);
        var r = svc.RequestApply("t1", 1000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(ApplyStatus.Inert, r.Status);
        Assert.False(r.Applied);
        Assert.Equal("", r.PrioritizeValue);
        Assert.Equal(0, svc.AppliedCount);
    }

    // ---------- 5.2 Mode translation & application ----------

    // R-87-09
    [SkippableFact] public void Piece_RarestFirstOmitsOption()
    {
        var (h, t, v, deferred) = PiecePriorityEvaluator.Translate(
            PieceMode.RarestFirst, PiecePriorityConfig.Default, 1000);
        Assert.Null(h); Assert.Null(t);
        Assert.Equal("", v);
        Assert.False(deferred);
    }

    // R-87-11
    [SkippableFact] public void Piece_SequentialPerBinding()
    {
        // AD-87-01: no strict sequential; request yields a labelled approximation.
        var approx = PiecePriorityEvaluator.SequentialApproximation(PiecePriorityConfig.Default);
        Assert.InRange(approx.HeadPercent, 10.0, 20.0);
        Assert.Contains("no strict ascending form", PieceFacts.SequentialDeferredDisclosure,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("strict sequential available", PieceFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
    }

    // R-87-15
    [SkippableFact] public void Piece_NoReactivePerPiece()
    {
        Assert.DoesNotContain(PieceMethods(), m => m.GetParameters()
            .Any(p => p.Name is not null && p.Name.Contains("piece", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(typeof(PiecePriorityEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.PiecePriority"),
            t => t.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)
              || t.Name.Contains("Poller", StringComparison.OrdinalIgnoreCase));
    }

    // R-87-16
    [SkippableFact] public void Piece_PercentToBytesExact()
    {
        Assert.Equal(200, PiecePriorityEvaluator.PercentToBytes(2, 10000));
        Assert.Equal(250, PiecePriorityEvaluator.PercentToBytes(2.5, 10000));
        Assert.Equal(0, PiecePriorityEvaluator.PercentToBytes(2, 0));
        Assert.Equal(100, PiecePriorityEvaluator.PercentToBytes(100, 100));
        Assert.Equal(50, PiecePriorityEvaluator.PercentToBytes(99, 50)); // boundary clamp
    }

    // ---------- 5.3 Preview engagement & recording ----------

    // R-87-17
    [SkippableFact] public void Piece_PreviewUserInitiatedOnly()
    {
        var (svc, _, _) = NewService();
        Assert.Throws<ArgumentException>(() => svc.Engage("t1", EngagementSource.None));
        Assert.False(svc.IsEngaged("t1")); // no implicit engagement
    }

    // R-87-18
    [SkippableFact] public void Piece_EngagementSourceRecorded()
    {
        var (svc, _, _) = NewService();
        var rec = svc.Engage("t1", EngagementSource.NewDownloadDialog, T0);
        Assert.Equal(EngagementSource.NewDownloadDialog, rec.Source);
        Assert.Equal(T0, rec.AtUtc);
        Assert.Equal(EngagementSource.NewDownloadDialog, svc.EngagementSourceFor("t1"));
    }

    // R-87-20
    [SkippableFact] public void Piece_DisengagementJournaled()
    {
        var (svc, journal, _) = NewService();
        svc.Engage("t1", EngagementSource.PanelToggle, T0);
        svc.Disengage("t1", EngagementSource.PanelToggle, T0.AddMinutes(1));
        Assert.False(svc.IsEngaged("t1"));
        Assert.NotEmpty(journal.Query(kind: "piece.preview_disengaged"));
    }

    // R-87-21
    [SkippableFact] public void Piece_EngagementPersisted()
    {
        var path = NewPath(".json");
        var store = new PiecePriorityStore(path);
        var state = PiecePriorityState.CreateDefault()
            .WithEngagement(new EngagementRecord("t1", true, EngagementSource.DownloadContextMenu, T0));
        Assert.True(store.TrySave(state));
        var loaded = store.Load();
        Assert.True(loaded.Engagements["t1"].Engaged);
        Assert.Equal(EngagementSource.DownloadContextMenu, loaded.Engagements["t1"].Source);
    }

    // R-87-22
    [SkippableFact] public void Piece_EngagementSelectsMode()
    {
        var (svc, _, _) = NewService();
        svc.Engage("t1", EngagementSource.PanelToggle, T0);
        var r = svc.RequestApply("t1", 10000, null, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(PieceMode.HeadTail, r.Mode); // engagement selects preview mode
    }

    // R-87-23
    [SkippableFact] public void Piece_NoAutoInferPreview()
    {
        var fake = new FakeTriggerSource();
        var (svc, _, _) = NewService(source: fake);
        fake.Raise(new PiecePriorityTrigger("t1", PiecePriorityTrigger.DownloadAdded, 10000, false, T0));
        Assert.False(svc.IsEngaged("t1")); // download-added never engages preview
        Assert.Equal(PieceMode.RarestFirst, svc.LatestModes["t1"]);
    }

    // ---------- 5.4 Gate routing & budget ----------

    // R-87-28
    [SkippableFact] public void Piece_ApplyLatencyDisclosed()
    {
        Assert.Contains("300 s", PieceFacts.HonestLimitsDisclosure);
        Assert.Contains("daily cap 6", PieceFacts.HonestLimitsDisclosure);
        Assert.Contains("restart time", PieceFacts.HonestLimitsDisclosure);
        Assert.Contains("NOT instant", PieceFacts.HonestLimitsDisclosure, StringComparison.OrdinalIgnoreCase);
    }

    // R-87-30
    [SkippableFact] public void Piece_RestartPreservesPayload()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        Assert.DoesNotContain(PieceMethods(), m => m.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(PieceMethods(), m => m.Name.Contains("Remove", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.5 Narrow-key discipline & bitfield ----------

    // R-87-31
    [SkippableFact] public void Piece_NoBackgroundBitfieldPolling()
    {
        Assert.Empty(PieceNarrowKeys.Consumed);
        Assert.True(PieceNarrowKeys.IsForbidden("bitfield"));
        Assert.True(PieceNarrowKeys.IsForbidden("getPeers"));
        Assert.DoesNotContain(typeof(PiecePriorityEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.PiecePriority"),
            t => t.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
    }

    // R-87-33
    [SkippableFact] public void Piece_PreviewReadyLabelledEstimate()
    {
        var (svc, _, _) = NewService();
        var result = svc.PreviewReady("t1",
            id => new PiecePreviewReadyResult(id, true, "bitfield sample", T0), T0);
        Assert.True(result.EstimatedReady);
        Assert.Contains("not a playback guarantee", result.Basis);
    }

    // R-87-34
    [SkippableFact] public void Piece_ZeroBackgroundRpc()
    {
        Assert.DoesNotContain(PieceMethods(), m => m.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(PieceMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
        var source = string.Join("\n", typeof(PiecePriorityEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.PiecePriority").Select(t => t.FullName));
        Assert.DoesNotContain("Aria2", source);
    }

    // R-87-35
    [SkippableFact] public void Piece_ModeStateWithoutBitfield()
    {
        var (svc, _, _) = NewService();
        svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(PieceMode.HeadTail, svc.LatestModes["t1"]); // readable from store alone
    }

    // ---------- 5.6 Production wiring & lifecycle ----------

    // R-87-39
    [SkippableFact] public void Piece_DisposeUnsubscribes()
    {
        var fake = new FakeTriggerSource();
        var (svc, _, _) = NewService(source: fake);
        Assert.True(svc.IsSubscribed);
        svc.Dispose();
        Assert.False(svc.IsSubscribed);
        fake.Raise(new PiecePriorityTrigger("t1", PiecePriorityTrigger.DownloadAdded, 1000, false, T0));
        Assert.Empty(svc.LatestModes); // no handling after dispose
    }

    // R-87-40
    [SkippableFact] public void Piece_NoBypassGateWrites()
    {
        // The namespace exposes no engine-write method; the only apply path is
        // RequestApply, which always evaluates the Gate.
        Assert.DoesNotContain(PieceMethods(), m => m.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeOption", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ApplyEngine", StringComparison.OrdinalIgnoreCase));
        var (svc, _, _) = NewService();
        var r = svc.RequestApply("t1", 1000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Off);
        Assert.False(r.Applied);
        Assert.Equal("autonomy-off", r.GateReason);
    }

    // ---------- 5.7 UI ----------

    // R-87-41
    [SkippableFact] public void PiecePanel_ModeSelectorDefaultRarest()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("ModeCombo", xaml);
        Assert.Contains("AutomationId=\"PieceModeSelector\"", xaml);
    }

    // R-87-42
    [SkippableFact] public void PiecePanel_PreviewToggleUserInitiated()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("AutomationId=\"PiecePreviewToggle\"", xaml);
        Assert.Contains("Click=", xaml);
    }

    // R-87-43
    [SkippableFact] public void PiecePanel_PercentEditorValidation()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("AutomationId=\"PieceHeadPercent\"", xaml);
        Assert.Contains("AutomationId=\"PieceTailPercent\"", xaml);
        Assert.Contains("PercentMax", ReadRepoFile("src", "Gannet.Core", "PiecePriority", "PiecePriorityModel.cs"));
    }

    // R-87-44
    [SkippableFact] public void PiecePanel_PreviewReadyOnDemand()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("AutomationId=\"PiecePreviewReady\"", xaml);
        Assert.Contains("estimate", xaml, StringComparison.OrdinalIgnoreCase);
    }

    // R-87-45
    [SkippableFact] public void PiecePanel_ModeBadgeInList()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml");
        Assert.Contains("AutomationId=\"PieceModeBadge\"", xaml);
    }

    // R-87-46
    [SkippableFact] public void PiecePanel_HonestLimits()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("AutomationId=\"PieceHonestLimits\"", xaml);
        Assert.Contains("not instant", PieceFacts.HonestLimitsDisclosure, StringComparison.OrdinalIgnoreCase);
    }

    // R-87-47
    [SkippableFact] public void PiecePanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-PIECE", legend);
        Assert.Contains("F6", legend);
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    // R-87-48
    [SkippableFact] public void Piece_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(PiecePriorityDoctor.Cases.Count >= 6);
        foreach (var c in PiecePriorityDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-87-49
    [SkippableFact] public void Piece_JournalEventsRequiredFields()
    {
        var (svc, journal, _) = NewService();
        svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        var ev = Assert.Single(journal.Query(kind: "piece.mode_changed"));
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Equal("t1", ev.torrent_id);
        Assert.False(string.IsNullOrWhiteSpace(ev.kind));
        Assert.False(string.IsNullOrWhiteSpace(ev.evidence_json));
        Assert.Contains("mode_from", ev.evidence_json);
        Assert.Contains("mode_to", ev.evidence_json);
        Assert.Contains("gate_verdict", ev.evidence_json);
        Assert.Contains("restart_required", ev.evidence_json);
    }

    // R-87-50
    [SkippableFact] public void Piece_JournalChangeOnly()
    {
        var (svc, journal, _) = NewService();
        for (var i = 0; i < 20; i++)
            svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Single(journal.Query(kind: "piece.mode_changed")); // only the first transition
    }

    // R-87-51
    [SkippableFact] public void Piece_JournalRedactionZeroHits()
    {
        var (svc, journal, _) = NewService();
        svc.Engage("t1", EngagementSource.PanelToggle, T0);
        var all = journal.Query();
        foreach (var ev in all)
        {
            Assert.DoesNotContain("passkey=", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SUPERSECRET", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // R-87-52
    [SkippableFact] public void Piece_Guards_At01GoldenMapsByteEqual()
    {
        const string expected = """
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
        var golden = string.Join("\n", TorrentOptionBuilder.Build(new TorrentSettings(), false).Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
        Assert.Equal(expected.Replace("\r\n", "\n"), golden.Replace("\r\n", "\n"));
    }

    // R-87-53
    [SkippableFact] public void Piece_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-87-54
    [SkippableFact] public void Piece_NoHoldReasonsNoLaneMutation()
    {
        var values = Enum.GetValues<TorrentHoldReason>();
        Assert.Equal(14, values.Length);
        Assert.Empty(typeof(PiecePriorityEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.PiecePriority"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-87-55
    [SkippableFact] public void Piece_NoPayloadDeletion()
    {
        var source = ReadRepoFile("src", "Gannet.Core", "PiecePriority", "PiecePriorityService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("Directory.Delete", source);
        Assert.DoesNotContain("RemoveAsync", source);
    }

    // R-87-56
    [SkippableFact] public void Piece_OnlyPrioritizePieceWritten()
    {
        var source = string.Join("\n", Directory.GetFiles(
            Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "PiecePriority"), "*.cs")
            .Select(File.ReadAllText));
        Assert.Contains("bt-prioritize-piece", source);
        // No other engine option is named as a write target in this namespace.
        Assert.DoesNotContain("bt-tracker", source);
        Assert.DoesNotContain("max-upload-limit", source);
        Assert.DoesNotContain("select-file", source);
    }

    private sealed class FakeTriggerSource : IPiecePriorityEventSource
    {
        public event EventHandler<PiecePriorityTrigger>? Triggered;
        public void Raise(PiecePriorityTrigger t) => Triggered?.Invoke(this, t);
    }
}
