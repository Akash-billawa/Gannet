using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;

namespace Gannet.Core.Tests.PiecePriority;

// TASK 0.87 residual (F6 / AD-87-01 / R-87-11): a Sequential request must be a
// labelled head-heavy HeadTail approximation. It is not a third mode and must
// never be presented as strict ascending downloading.
public sealed class Task087SequentialApproximationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task087SequentialApproximationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pp087-seq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private (PiecePriorityService svc, TorrentJournal journal) NewService(PiecePriorityConfig? config = null)
    {
        var journal = new TorrentJournal(Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db"));
        var state = PiecePriorityState.CreateDefault();
        if (config is not null) state = state.WithConfig(config);
        return (new PiecePriorityService(state, clock: () => T0, journal: journal), journal);
    }

    [Fact]
    public void Sequential_UsesHeadHeavyApproximation()
    {
        var (svc, _) = NewService();

        var result = svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        Assert.True(result.Applied);
        Assert.Equal(PieceMode.HeadTail, result.Mode);
        Assert.True(result.SequentialApproximation);
        Assert.Equal(1_000, result.HeadBytes); // raised from 2% to 10%
        Assert.Equal(200, result.TailBytes);   // capped at 2%
        Assert.Equal("head=1000,tail=200", result.PrioritizeValue);
    }

    [Fact]
    public void Sequential_RespectsUserHeadWithinRange()
    {
        var (svc, _) = NewService(new PiecePriorityConfig(HeadPercent: 18, TailPercent: 4));

        var result = svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        Assert.Equal(1_800, result.HeadBytes);
        Assert.Equal(200, result.TailBytes);
    }

    [Fact]
    public void Sequential_DisclosesNoStrictAscending()
    {
        var (svc, _) = NewService();

        var result = svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        Assert.Contains(PieceFacts.SequentialDeferredDisclosure, result.Disclosure);
        Assert.Contains("no strict ascending form", result.Disclosure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("strict sequential available", result.Disclosure,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("inorder", result.PrioritizeValue, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sequential_JournalRecordsApproximation()
    {
        var (svc, journal) = NewService();

        svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        var ev = Assert.Single(journal.Query(kind: "piece.mode_changed"));
        Assert.Contains("sequential_approximation", ev.evidence_json);
        Assert.Contains("true", ev.evidence_json);
    }

    [Fact]
    public void Sequential_DoesNotPersistRaisedPercentages()
    {
        var (svc, _) = NewService();

        svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        Assert.Equal(2.0, svc.Config.HeadPercent);
        Assert.Equal(2.0, svc.Config.TailPercent);

        // A later plain HeadTail apply keeps the user's saved 2% values.
        var plain = svc.RequestApply("t1", 10_000, PieceMode.HeadTail, false,
            TorrentAutonomyLevel.Automatic, T0.AddMinutes(10));
        Assert.False(plain.SequentialApproximation);
        Assert.Equal(200, plain.HeadBytes);
        Assert.Equal(200, plain.TailBytes);
    }

    [Fact]
    public void Sequential_FlagIgnoredForRarestFirst()
    {
        var (svc, _) = NewService();

        var result = svc.RequestApply("t1", 10_000, PieceMode.RarestFirst, false,
            TorrentAutonomyLevel.Automatic, T0, sequentialApproximation: true);

        Assert.False(result.SequentialApproximation);
        Assert.Equal("", result.PrioritizeValue);
    }
}
