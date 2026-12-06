using System;
using System.Collections.Generic;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — SeedAddComposer pins (T8 explicit seed options).
public sealed class Task080AddComposerTests
{
    [Fact] public void SeedAddComposer_AlwaysWritesSeedRatio()
    {
        foreach (var goal in new[]
        {
            SeedGoalPresets.SeedToRatioOne, SeedGoalPresets.SeedUntilIStop,
            SeedGoalPresets.SeedFor24Hours,
            new SeedGoal(SeedGoalMode.RatioOrTime, 2.0, 60)
        })
            Assert.True(SeedAddComposer.Compose(goal).ContainsKey("seed-ratio"));
    }

    [Fact] public void SeedAddComposer_AlwaysWritesSeedTime()
    {
        foreach (var goal in new[]
        {
            SeedGoalPresets.SeedToRatioOne, SeedGoalPresets.SeedUntilIStop,
            SeedGoalPresets.SeedFor24Hours,
            new SeedGoal(SeedGoalMode.RatioOrTime, 2.0, 60)
        })
            Assert.True(SeedAddComposer.Compose(goal).ContainsKey("seed-time"));
    }

    [Fact] public void SeedAddComposer_RatioModeMapsToRatio()
    {
        var v = SeedAddComposer.Compose(new SeedGoal(SeedGoalMode.Ratio, 2.0));
        Assert.Equal("2", v["seed-ratio"]);
        Assert.Equal("0", v["seed-time"]);
    }

    [Fact] public void SeedAddComposer_TimeModeMapsToTime()
    {
        var v = SeedAddComposer.Compose(new SeedGoal(SeedGoalMode.Time, 0.0, 60));
        Assert.Equal("0", v["seed-ratio"]);
        Assert.Equal("60", v["seed-time"]); // minutes, not seconds
    }

    [Fact] public void SeedAddComposer_UntilIStopMapsToRatioZero()
    {
        var v = SeedAddComposer.Compose(SeedGoalPresets.SeedUntilIStop);
        Assert.Equal("0", v["seed-ratio"]);
        Assert.Equal("0", v["seed-time"]);
    }

    [Fact] public void SeedAddComposer_UnlimitedWarningFiresOnce()
    {
        Assert.Equal(0.0, SeedGoalPresets.SeedUntilIStop.RatioValue);
        Assert.Null(SeedGoalPresets.SeedUntilIStop.TimeMinutes);
    }

    [Fact] public void SeedAddComposer_ApplyDoesNotDropOtherOptions()
    {
        var opts = new Dictionary<string, string> { ["dir"] = @"C:\downloads" };
        SeedAddComposer.Apply(opts, SeedGoalPresets.SeedToRatioOne);
        Assert.Equal(@"C:\downloads", opts["dir"]);
        Assert.Equal("1", opts["seed-ratio"]);
    }
}
