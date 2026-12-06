using System;
using System.Collections.Generic;
using System.Globalization;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21 / T8): every add writes seed-ratio and seed-time EXPLICITLY
// from the goal model — for both the magnet and .torrent paths. No torrent is
// ever added with aria2's implicit 1.0 default.
public static class SeedAddComposer
{
    public static IReadOnlyDictionary<string, string> Compose(SeedGoal goal)
    {
        var ratio = goal.Mode switch
        {
            SeedGoalMode.Ratio => goal.RatioValue ?? 1.0,
            SeedGoalMode.RatioOrTime => goal.RatioValue ?? 0.0,
            SeedGoalMode.Time => 0.0,
            SeedGoalMode.Unlimited or SeedGoalMode.UntilIStop => 0.0,
            _ => 1.0
        };
        var time = goal.Mode switch
        {
            SeedGoalMode.Time => goal.TimeMinutes ?? 0,
            SeedGoalMode.RatioOrTime => goal.TimeMinutes ?? 0,
            _ => 0
        };
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["seed-ratio"] = ratio.ToString("0.########", CultureInfo.InvariantCulture),
            ["seed-time"] = time.ToString(CultureInfo.InvariantCulture) // aria2 seed-time is MINUTES
        };
    }

    // Merge into an existing add-option map without dropping the explicit pair.
    public static IDictionary<string, string> Apply(IDictionary<string, string> options, SeedGoal goal)
    {
        foreach (var kv in Compose(goal)) options[kv.Key] = kv.Value;
        return options;
    }
}
