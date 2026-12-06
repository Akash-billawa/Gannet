using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.PiecePriority;

// TASK 0.87 (F6, §5): the 14 FROZEN integration pins —
// {10,12,13,14,19,24,25,26,27,29,32,36,37,38}. Wiring pins (36/37) assert the
// shipped composition-root source; DP-07 proves it at runtime in the real app.
public sealed class Task087IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task087IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pp087-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private (PiecePriorityService svc, TorrentJournal journal, InMemoryPieceGateBudgetSource budget) NewService(
        PiecePriorityConfig? config = null, DateTimeOffset? now = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new InMemoryPieceGateBudgetSource();
        var state = PiecePriorityState.CreateDefault();
        if (config is not null) state = state.WithConfig(config);
        return (new PiecePriorityService(state, budget, () => now ?? T0, journal), journal, budget);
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

    // R-87-10
    [SkippableFact] public void Piece_HeadTailTranslates()
    {
        var cfg = new PiecePriorityConfig(HeadPercent: 2, TailPercent: 2);
        var (h, t, v, deferred) = PiecePriorityEvaluator.Translate(PieceMode.HeadTail, cfg, 10000);
        Assert.Equal(200, h);
        Assert.Equal(200, t);
        Assert.Equal("head=200,tail=200", v);
        Assert.False(deferred);
    }

    // R-87-12
    [SkippableFact] public void Piece_FileSizesOnDemandAtApply()
    {
        var (svc, _, _) = NewService();
        // File size is supplied by the caller at apply time, not read on a cadence.
        var r1 = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(200, r1.HeadBytes);
        var r2 = svc.RequestApply("t2", 50000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(1000, r2.HeadBytes);
        Assert.Empty(PieceNarrowKeys.Consumed); // no background consumption
    }

    // R-87-13
    [SkippableFact] public void Piece_ApplyRespectsLiveOrRestart()
    {
        var (svc, _, _) = NewService();
        var rarest = svc.RequestApply("a", 10000, PieceMode.RarestFirst, false, TorrentAutonomyLevel.Automatic);
        Assert.False(rarest.RestartRequired);  // no option write
        var headTail = svc.RequestApply("b", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.True(headTail.RestartRequired); // confirmed restart-scope (AD-87-01)
        Assert.Equal("head=200,tail=200", headTail.PrioritizeValue);
    }

    // R-87-14
    [SkippableFact] public void Piece_RestartApplyRecordsPending()
    {
        var (svc, journal, _) = NewService();
        var r = svc.RequestApply("b", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.True(r.RestartRequired);
        var ev = Assert.Single(journal.Query(kind: "piece.restart_pending"));
        Assert.Contains("\"restart_required\":true", ev.evidence_json);
        Assert.Contains("mode_to", ev.evidence_json);
    }

    // R-87-19
    [SkippableFact] public void Piece_EngagementJournaled()
    {
        var (svc, journal, _) = NewService();
        svc.Engage("t1", EngagementSource.NewDownloadDialog, T0);
        var ev = Assert.Single(journal.Query(kind: "piece.preview_engaged"));
        Assert.Equal("t1", ev.torrent_id);
        Assert.Equal("user", ev.actor);
        Assert.Contains("NewDownloadDialog", ev.evidence_json);
    }

    // R-87-24
    [SkippableFact] public void Piece_AllAppliesThroughGate()
    {
        var (svc, _, _) = NewService();
        // Off, AskFirst, Automatic-on-private, and Automatic all produce a Gate reason.
        var off = svc.RequestApply("a", 1000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Off);
        Assert.Equal("autonomy-off", off.GateReason);
        var ask = svc.RequestApply("b", 1000, PieceMode.HeadTail, false, TorrentAutonomyLevel.AskFirst);
        Assert.Equal("ask-first-required", ask.GateReason);
        var ok = svc.RequestApply("c", 1000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal("allowed", ok.GateReason);
        Assert.True(ok.Applied);
    }

    // R-87-25
    [SkippableFact] public void Piece_GateCooldownRespected()
    {
        var (svc, _, _) = NewService();
        var first = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic, T0);
        Assert.True(first.Applied);
        var second = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic, T0.AddSeconds(30));
        Assert.False(second.Applied);
        Assert.Equal("cooldown-active", second.GateReason);
        var after = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic, T0.AddSeconds(301));
        Assert.True(after.Applied);
    }

    // R-87-26
    [SkippableFact] public void Piece_GateDailyCapRespected()
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new FixedBudget(actionsToday: TorrentActionGatePolicy.DefaultMaxAutomaticActionsPerDay);
        var svc = new PiecePriorityService(PiecePriorityState.CreateDefault(), budget,
            () => T0, journal);
        var r = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("daily-cap-exhausted", r.GateReason);
    }

    // R-87-27
    [SkippableFact] public void Piece_GateFlapGuardRespected()
    {
        var journal = new TorrentJournal(NewPath(".db"));
        var budget = new FixedBudget(recentFlaps: Enumerable.Range(0, TorrentActionGatePolicy.DefaultMaxStateFlapsInWindow)
            .Select(i => T0.AddSeconds(-i * 10)).ToArray());
        var svc = new PiecePriorityService(PiecePriorityState.CreateDefault(), budget, () => T0, journal);
        var r = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("circuit-breaker-flap", r.GateReason);
    }

    // R-87-29
    [SkippableFact] public void Piece_PrivateAskFirstOnRestart()
    {
        var (svc, _, _) = NewService();
        var r = svc.RequestApply("private", 10000, PieceMode.HeadTail, true, TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("ask-first-required", r.GateReason);
        Assert.False(r.RestartRequired); // no unauthorized restart
    }

    // R-87-32
    [SkippableFact] public void Piece_BitfieldOnDemandOnly()
    {
        var (svc, _, _) = NewService();
        var calls = 0;
        var r = svc.PreviewReady("t1", id =>
        {
            calls++;
            return new PiecePreviewReadyResult(id, true, "on-demand bitfield read", T0);
        }, T0);
        Assert.Equal(1, calls);   // exactly one on-demand read, none implicit
        Assert.True(r.EstimatedReady);
        Assert.Equal(0, svc.AppliedCount); // no engine write from an inspection
    }

    // R-87-36 — source-level pin; runtime proof is DP-07 (shipped app).
    [SkippableFact] public void Piece_ProductionCompositionRootWired()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("Piece = new PiecePriorityHost(", settings);
        Assert.Contains("DownloadManager.PiecePriorityHook", settings);
        var host = ReadRepoFile("src", "Gannet.Shell", "PiecePriorityHost.cs");
        Assert.Contains("public PiecePriorityHost(string profileRoot, TorrentJournal journal)", host);
        Assert.Contains("NO C1 contributor", host);
    }

    // R-87-37
    [SkippableFact] public void Piece_EventDrivenNoNewLoop()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "PiecePriorityHost.cs");
        Assert.DoesNotContain("new Timer", host);
        Assert.DoesNotContain("DispatcherTimer", host);
        Assert.Contains("PiecePriorityTrigger", host);
        var svc = ReadRepoFile("src", "Gannet.Core", "PiecePriority", "PiecePriorityService.cs");
        Assert.DoesNotContain("new Timer", svc);
        Assert.DoesNotContain("while (true)", svc);
    }

    // R-87-38
    [SkippableFact] public void Piece_MasterOffInert()
    {
        var (svc, journal, _) = NewService(new PiecePriorityConfig(MasterEnabled: false));
        var r = svc.RequestApply("t1", 10000, PieceMode.HeadTail, false, TorrentAutonomyLevel.Automatic);
        Assert.Equal(ApplyStatus.Inert, r.Status);
        Assert.False(r.Applied);
        Assert.Equal("", r.PrioritizeValue);
        Assert.Equal(0, svc.ApplyRequestCount);
        Assert.Empty(journal.Query(kind: "piece.mode_changed"));
    }

    private sealed class FixedBudget : IPieceGateBudgetSource
    {
        private readonly int _actions;
        private readonly IReadOnlyList<DateTimeOffset> _flaps;
        public FixedBudget(int actionsToday = 0, IReadOnlyList<DateTimeOffset>? recentFlaps = null)
        { _actions = actionsToday; _flaps = recentFlaps ?? Array.Empty<DateTimeOffset>(); }
        public DateTimeOffset? LastActionUtc(string torrentId) => null;
        public int ActionsToday(string torrentId) => _actions;
        public IReadOnlyList<DateTimeOffset> RecentFlaps(string torrentId) => _flaps;
        public void RecordAction(string torrentId, DateTimeOffset atUtc) { }
    }
}
