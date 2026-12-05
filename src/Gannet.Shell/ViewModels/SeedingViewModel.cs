using System;
using System.Collections.ObjectModel;
using Gannet.Core.Journal;
using Gannet.Core.Seeding;

namespace Gannet.Shell.ViewModels;

public sealed class SeedingRow
{
    public string ReaadmId { get; set; } = "";
    public string InfohashShort { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Goal { get; set; } = "";
    public string LocalRatio { get; set; } = "0.00 (local)";
    public string Source { get; set; } = "";
    public bool Locked { get; set; }
}

// TASK 0.80 (F21): view model for the F16 seeding panel. The local ratio is
// always labelled "local"; tracker-reported ratio is an F16 forward ref.
public sealed class SeedingViewModel
{
    private readonly SeedGoalStore _goals;
    private readonly RatioLedger _ledger;
    private readonly TorrentJournal _journal;

    public SeedingViewModel(SeedGoalStore goals, RatioLedger ledger, TorrentJournal journal)
    { _goals = goals; _ledger = ledger; _journal = journal; Rows = new ObservableCollection<SeedingRow>(); }

    public ObservableCollection<SeedingRow> Rows { get; }
    public string Status { get; set; } = "Ready.";
    public string Warning { get; set; } = "";

    public void Load()
    {
        Rows.Clear();
        foreach (var g in _goals.All())
        {
            var ratio = _ledger.Get(g.ReaadmId);
            Rows.Add(new SeedingRow
            {
                ReaadmId = g.ReaadmId,
                InfohashShort = g.InfohashShort,
                Mode = g.Goal.Mode.ToString(),
                Goal = g.Goal.Mode switch
                {
                    SeedGoalMode.Ratio => $"ratio {g.Goal.RatioValue:0.##}",
                    SeedGoalMode.Time => $"{g.Goal.TimeMinutes} min",
                    SeedGoalMode.RatioOrTime => $"ratio {g.Goal.RatioValue:0.##} or {g.Goal.TimeMinutes} min",
                    _ => "unlimited"
                },
                LocalRatio = $"{ratio?.LocalRatio ?? 0:0.00} (local)",
                Source = g.Goal.Source.ToString(),
                Locked = g.Locked
            });
        }
        Status = $"{Rows.Count} seeding goal(s). Tracker ratio with F16.";
    }

    public string SetGoal(string reaadmId, SeedGoal goal, DateTimeOffset now)
    {
        if (!_goals.Set(reaadmId, "—", goal, now)) return "Refused: goal is Locked.";
        var warn = new UnlimitedSeedingWarning(_goals, _journal).Evaluate(reaadmId, goal, now);
        Warning = warn.Required ? warn.Message : "";
        Load();
        return $"Goal set: {goal.Mode}." + (warn.Required ? " WARNING: unlimited seeding." : "");
    }

    public string Evaluate(string reaadmId, double localRatio, TimeSpan elapsed, DateTimeOffset now)
    {
        var goal = _goals.Get(reaadmId)?.Goal ?? SeedGoalPresets.SeedToRatioOne;
        var r = new SeedGoalEvaluator(_journal).Evaluate(reaadmId,
            new SeedEvaluationInput(goal, localRatio, elapsed), now);
        return r.GoalMet ? $"Goal met ({r.Reason}); force-save before stop." : "Seeding; goal not met.";
    }
}
