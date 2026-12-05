using System;
using System.Collections.Generic;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): the three shipped presets. "Seed to ratio 1.0" is the
// aria2 default but is written explicitly (T8) so no torrent stops seeding
// because of a silent implicit 1.0.
public static class SeedGoalPresets
{
    public static readonly SeedGoal SeedToRatioOne =
        new(SeedGoalMode.Ratio, RatioValue: 1.0, Source: SeedGoalSource.Default);
    public static readonly SeedGoal SeedUntilIStop =
        new(SeedGoalMode.UntilIStop, RatioValue: 0.0, Source: SeedGoalSource.Default);
    public static readonly SeedGoal SeedFor24Hours =
        new(SeedGoalMode.Time, RatioValue: 0.0, TimeMinutes: 1440, Source: SeedGoalSource.Default);

    public static IReadOnlyList<(string Id, string Name, SeedGoal Goal)> All { get; } =
        new[]
        {
            ("builtin-ratio-1", "Seed to ratio 1.0", SeedToRatioOne),
            ("builtin-until-stop", "Seed until I stop", SeedUntilIStop),
            ("builtin-24h", "Seed for 24h", SeedFor24Hours)
        };

    public static SeedGoal? ById(string id)
    {
        foreach (var p in All) if (p.Id == id) return p.Goal;
        return null;
    }
}
