using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — SeedGoalEvaluator pins.
public sealed class Task080EvaluatorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly SeedGoalEvaluator _eval;

    public Task080EvaluatorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j080e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _eval = new SeedGoalEvaluator(_journal);
    }
    public void Dispose() { _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void Evaluator_RatioGoalMetWhenLocalRatioReached()
    {
        var r = _eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Ratio, 1.0), 1.1, TimeSpan.FromMinutes(5)), Now);
        Assert.True(r.GoalMet);
        Assert.Equal("ratio", r.Reason);
    }

    [Fact] public void Evaluator_TimeGoalMetWhenElapsedReached()
    {
        var r = _eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Time, 0.0, 2), 0.1, TimeSpan.FromMinutes(2)), Now);
        Assert.True(r.GoalMet);
        Assert.Equal("time", r.Reason);
    }

    [Fact] public void Evaluator_RatioOrTimeEndsOnFirstSatisfied()
    {
        var goal = new SeedGoal(SeedGoalMode.RatioOrTime, 2.0, 60);
        var byTime = _eval.Evaluate("a", new SeedEvaluationInput(goal, 0.1, TimeSpan.FromMinutes(61)), Now);
        Assert.True(byTime.GoalMet);
        Assert.Equal("time", byTime.Reason); // ratio not reached, time is
        var byRatio = _eval.Evaluate("a", new SeedEvaluationInput(goal, 2.5, TimeSpan.FromMinutes(5)), Now);
        Assert.Equal("ratio", byRatio.Reason);
    }

    [Fact] public void Evaluator_UnlimitedNeverMet()
    {
        Assert.False(_eval.Evaluate("a", new SeedEvaluationInput(SeedGoalPresets.SeedUntilIStop, 99, TimeSpan.FromDays(99)), Now).GoalMet);
        Assert.False(_eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Unlimited), 99, TimeSpan.FromDays(99)), Now).GoalMet);
    }

    [Fact] public void Evaluator_ForceSaveSetBeforeStop()
    {
        var met = _eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Ratio, 1.0), 1.0, TimeSpan.FromMinutes(1)), Now);
        var notMet = _eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Ratio, 2.0), 1.0, TimeSpan.FromMinutes(1)), Now);
        Assert.True(met.ForceSaveBeforeStop);
        Assert.False(notMet.ForceSaveBeforeStop);
    }

    [Fact] public void Evaluator_GoalMetJournalsLocalRatioAndElapsed()
    {
        _eval.Evaluate("a", new SeedEvaluationInput(new SeedGoal(SeedGoalMode.Ratio, 1.0), 1.25, TimeSpan.FromMinutes(7)), Now);
        var ev = _journal.Query(kind: "seed.goal_met");
        Assert.NotEmpty(ev);
        Assert.Contains("local_ratio", ev[0].evidence_json);
        Assert.Contains("elapsed_minutes", ev[0].evidence_json);
    }
}
