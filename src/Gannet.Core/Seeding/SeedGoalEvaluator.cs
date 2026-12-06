using System;
using Gannet.Core.Journal;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): periodic (60 s) seed-goal evaluation. Goals are local only
// (uploadLength / completedLength); unlimited/until_i_stop never complete.
// On goal met, force-save=true is set BEFORE the stop so .aria2 survives.
public sealed record SeedEvaluationInput(
    SeedGoal Goal, double LocalRatio, TimeSpan ElapsedSincePayloadComplete);

public sealed record SeedEvaluationResult(
    bool GoalMet, string? Reason, bool ForceSaveBeforeStop,
    double LocalRatio, double ElapsedMinutes);

public sealed class SeedGoalEvaluator
{
    private readonly TorrentJournal _journal;

    public SeedGoalEvaluator(TorrentJournal journal) { _journal = journal; }

    public SeedEvaluationResult Evaluate(string reaadmId, SeedEvaluationInput input, DateTimeOffset now)
    {
        var g = input.Goal;
        var elapsedMin = input.ElapsedSincePayloadComplete.TotalMinutes;
        bool met;
        string? reason = null;

        switch (g.Mode)
        {
            case SeedGoalMode.Unlimited:
            case SeedGoalMode.UntilIStop:
                met = false;
                break;
            case SeedGoalMode.Ratio:
                met = g.RatioValue is not null && input.LocalRatio >= g.RatioValue.Value;
                if (met) reason = "ratio";
                break;
            case SeedGoalMode.Time:
                met = g.TimeMinutes is not null && elapsedMin >= g.TimeMinutes.Value;
                if (met) reason = "time";
                break;
            case SeedGoalMode.RatioOrTime:
                var byRatio = g.RatioValue is not null && input.LocalRatio >= g.RatioValue.Value;
                var byTime = g.TimeMinutes is not null && elapsedMin >= g.TimeMinutes.Value;
                met = byRatio || byTime; // ends on FIRST satisfied
                if (met) reason = byRatio ? "ratio" : "time";
                break;
            default:
                met = false;
                break;
        }

        var result = new SeedEvaluationResult(met, reason, met, input.LocalRatio, elapsedMin);
        if (met)
            _journal.Append(JournalEvent.Create("seed.goal_met",
                evidence: new { reaadm_id = reaadmId, reason, local_ratio = input.LocalRatio,
                    elapsed_minutes = elapsedMin, local_ratio_label = true }));
        return result;
    }
}
