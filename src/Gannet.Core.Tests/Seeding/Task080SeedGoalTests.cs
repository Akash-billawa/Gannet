using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — SeedGoalStore / presets / unlimited warning pins.
public sealed class Task080SeedGoalTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly string _db;
    private readonly TorrentJournal _journal;
    private readonly SeedGoalStore _store;

    public Task080SeedGoalTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j080-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _db = Path.Combine(_dir, "seed_goals.db");
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _store = new SeedGoalStore(_db); _store.Open();
    }
    public void Dispose() { _store.Dispose(); _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void SeedGoalStore_RoundTripsGoal()
    {
        var goal = new SeedGoal(SeedGoalMode.Ratio, 2.0, null, SeedGoalSource.User, Now);
        Assert.True(_store.Set("reaadm-1", "abc123", goal, Now));
        var row = _store.Get("reaadm-1");
        Assert.NotNull(row);
        Assert.Equal(SeedGoalMode.Ratio, row!.Goal.Mode);
        Assert.Equal(2.0, row.Goal.RatioValue);
        Assert.Equal("abc123", row.InfohashShort);
    }

    [Fact] public void SeedGoalStore_PresetsSeeded()
    {
        Assert.Equal(3, SeedGoalPresets.All.Count);
        Assert.Equal(SeedGoalMode.Ratio, SeedGoalPresets.SeedToRatioOne.Mode);
        Assert.Equal(1.0, SeedGoalPresets.SeedToRatioOne.RatioValue);
        Assert.Equal(0.0, SeedGoalPresets.SeedUntilIStop.RatioValue);
        Assert.Equal(1440, SeedGoalPresets.SeedFor24Hours.TimeMinutes);
        Assert.NotNull(SeedGoalPresets.ById("builtin-ratio-1"));
    }

    [Fact] public void SeedGoalStore_SurvivesRestart()
    {
        _store.Set("reaadm-1", "abc", new SeedGoal(SeedGoalMode.Time, 0.0, 60, SeedGoalSource.User, Now), Now);
        _store.Dispose();
        using var again = new SeedGoalStore(_db); again.Open();
        Assert.Equal(60, again.Get("reaadm-1")!.Goal.TimeMinutes);
    }

    [Fact] public void SeedGoalStore_PerTorrentOverride()
    {
        _store.SetProfileDefault("builtin-full-speed", new SeedGoal(SeedGoalMode.Ratio, 1.0), Now);
        _store.Set("reaadm-1", "abc", new SeedGoal(SeedGoalMode.Ratio, 3.0, Source: SeedGoalSource.User), Now);
        Assert.Equal(3.0, _store.Resolve("reaadm-1", "builtin-full-speed").RatioValue);
    }

    [Fact] public void SeedGoalStore_ProfileDefaultInherited()
    {
        _store.SetProfileDefault("builtin-full-speed", new SeedGoal(SeedGoalMode.Ratio, 2.0), Now);
        Assert.Equal(2.0, _store.Resolve("reaadm-2", "builtin-full-speed").RatioValue);
        Assert.Equal(1.0, _store.Resolve("reaadm-3", null).RatioValue); // built-in default
    }

    [Fact] public void SeedGoalStore_LockedGoalNeverChangedByProfile()
    {
        _store.Set("reaadm-1", "abc", new SeedGoal(SeedGoalMode.Ratio, 3.0), Now);
        _store.SetLocked("reaadm-1", true, Now);
        _store.SetProfileDefault("builtin-full-speed", new SeedGoal(SeedGoalMode.Ratio, 1.0), Now);
        // A profile-driven Set must be refused for a Locked goal.
        Assert.False(_store.Set("reaadm-1", "abc", new SeedGoal(SeedGoalMode.Ratio, 1.0), Now));
        Assert.Equal(3.0, _store.Resolve("reaadm-1", "builtin-full-speed").RatioValue);
    }

    [Fact] public void SeedGoalStore_PayloadCompleteAtSurvivesRestart()
    {
        var complete = Now.AddMinutes(7);
        _store.Set("reaadm-1", "abc", SeedGoalPresets.SeedFor24Hours, Now);
        _store.SetPayloadCompleteAt("reaadm-1", complete, Now);
        _store.Dispose();
        using var again = new SeedGoalStore(_db); again.Open();
        Assert.Equal(complete, again.Get("reaadm-1")!.PayloadCompleteAt);
        var elapsed = Now.AddMinutes(9) - again.Get("reaadm-1")!.PayloadCompleteAt!.Value;
        Assert.Equal(2, elapsed.TotalMinutes); // timer starts at payload complete, not add
    }

    [Fact] public void UnlimitedWarning_FiresOnce()
    {
        var warn = new UnlimitedSeedingWarning(_store, _journal);
        var goal = SeedGoalPresets.SeedUntilIStop;
        _store.Set("reaadm-9", "def", goal, Now); // add writes the goal row first
        Assert.True(warn.Evaluate("reaadm-9", goal, Now).Required);
        warn.Acknowledge("reaadm-9", Now);
        Assert.False(warn.Evaluate("reaadm-9", goal, Now).Required);
        Assert.NotEmpty(_journal.Query(kind: "seed.unlimited_warning"));
    }
}
