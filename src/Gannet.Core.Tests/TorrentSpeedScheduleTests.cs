using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.52 (Feature F11 / B3, spec pages 9, 16, 19, 24, 26 OQ-12):
// pins the Speed schedule evaluator and the single-scheduler controller -
// boundary windows (same-day / overnight / 24h / none-day), change-only
// RPC gate, manual override semantics incl. the boundary-reset rule, and
// factory defaults staying golden-clean.
public sealed class TorrentSpeedScheduleTests
{
    private static TorrentSettings WeekdayNineToFive(long altDl = 131_072, long altUl = 65_536) => new()
    {
        SpeedScheduleEnabled = true,
        AlternateOverallDownloadLimitBytes = altDl,
        AlternateOverallUploadLimitBytes = altUl,
        SpeedScheduleStartMinutes = 9 * 60,
        SpeedScheduleEndMinutes = 17 * 60,
        SpeedScheduleDays = TorrentWeekdayMask.Weekdays
    };

    private static DateTime Make(int year, int month, int day, int hour, int minute)
        => new(year, month, day, hour, minute, 0, DateTimeKind.Local);

    [Fact]
    public void IsWindowActive_WeekdayWindow_SameDayBoundaries()
    {
        var s = WeekdayNineToFive();
        // 2026-11-09 is a Monday.
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 9, 9, 0)));
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 9, 16, 59)));
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 9, 8, 59)));
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 9, 17, 0)));
        // 2026-11-15 is a Sunday.
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 15, 12, 0)));
    }

    [Fact]
    public void IsWindowActive_OvernightWindow_MidnightWrap()
    {
        var s = new TorrentSettings
        {
            SpeedScheduleEnabled = true,
            SpeedScheduleStartMinutes = 22 * 60,
            SpeedScheduleEndMinutes = 6 * 60,
            SpeedScheduleDays = TorrentWeekdayMask.Friday
        };
        // 2026-11-13 is a Friday; Saturday 2026-11-14 inherits pre-midnight flag.
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 13, 23, 15)));
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 14, 4, 30)));
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 14, 6, 0)));
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 13, 21, 59)));
        // Tuesday (not flagged, and Monday not flagged either): inactive all day.
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(s, Make(2026, 11, 10, 23, 30)));
    }

    [Fact]
    public void IsWindowActive_NoneDay_And_TwentyFourHourWindow()
    {
        var none = new TorrentSettings { SpeedScheduleEnabled = true, SpeedScheduleDays = TorrentWeekdayMask.None };
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(none, Make(2026, 11, 9, 12, 0)));

        var allDayFriday = new TorrentSettings
        {
            SpeedScheduleEnabled = true,
            SpeedScheduleStartMinutes = 480,
            SpeedScheduleEndMinutes = 480, // equal -> 24h
            SpeedScheduleDays = TorrentWeekdayMask.Friday
        };
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(allDayFriday, Make(2026, 11, 13, 0, 1)));
        Assert.True(TorrentSpeedScheduleEvaluator.IsWindowActive(allDayFriday, Make(2026, 11, 13, 23, 59)));
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(allDayFriday, Make(2026, 11, 9, 12, 0)));

        var disabled = new TorrentSettings { SpeedScheduleEnabled = false, SpeedScheduleDays = TorrentWeekdayMask.All };
        Assert.False(TorrentSpeedScheduleEvaluator.IsWindowActive(disabled, Make(2026, 11, 9, 12, 0)));
    }

    private sealed class FakePush
    {
        public List<(long Dl, long Ul, string Mode)> Calls { get; } = new();
        public Func<long, long, string, Task<bool>> AsDelegate()
            => (dl, ul, mode) => { Calls.Add((dl, ul, mode)); return Task.FromResult(true); };
    }

    [Fact]
    public async Task Controller_ChangeOnlyGate_PushesEntryOnceAndExitOnce()
    {
        var settings = WeekdayNineToFive();
        var push = new FakePush();
        var audit = new List<string>();
        var controller = new TorrentSpeedScheduleController();

        // Inside the window (Monday 10:00): entry push alternate.
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 10, 0), push.AsDelegate(), audit.Add, "test"));
        Assert.Single(push.Calls);
        Assert.Equal((131_072L, 65_536L, "alternate"), push.Calls[0]);
        Assert.Equal("speed-schedule: mode=alternate dl=131072 ul=65536 reason=test", audit[0]);

        // Repeated ticks inside the window: no further RPC.
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 10, 1), push.AsDelegate(), audit.Add, "test"));
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 16, 59), push.AsDelegate(), audit.Add, "test"));
        Assert.Single(push.Calls);

        // Leaving the window (17:00): exactly one push with normal limits.
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 17, 0), push.AsDelegate(), audit.Add, "test"));
        Assert.Equal(2, push.Calls.Count);
        Assert.Equal((0L, 0L, "normal"), push.Calls[1]);

        // Repeated ticks outside: no further RPC.
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 17, 1), push.AsDelegate(), audit.Add, "test"));
        Assert.Equal(2, push.Calls.Count);
    }

    [Fact]
    public async Task Controller_ManualOverride_OutsideWindowAppliesAndBoundaryResets()
    {
        var settings = new TorrentSettings
        {
            SpeedScheduleEnabled = true,
            AlternateOverallDownloadLimitBytes = 200_000,
            AlternateOverallUploadLimitBytes = 100_000,
            SpeedScheduleStartMinutes = 12 * 60,  // 12:00
            SpeedScheduleEndMinutes = 14 * 60,    // 14:00
            SpeedScheduleDays = TorrentWeekdayMask.All
        };
        var push = new FakePush();
        var controller = new TorrentSpeedScheduleController();

        // Outside the window (11:00) with manual override ON -> alternate pair.
        controller.SetManualAlternateOverride(true);
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 11, 0), push.AsDelegate()));
        Assert.Equal((200_000L, 100_000L, "alternate"), push.Calls[^1]);
        Assert.True(controller.IsAlternateActive);
        Assert.Equal(true, controller.ManualAlternateOverride);

        // Manual override OFF -> normal pair.
        controller.SetManualAlternateOverride(false);
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 11, 1), push.AsDelegate()));
        Assert.Equal((0L, 0L, "normal"), push.Calls[^1]);
        Assert.False(controller.IsAlternateActive);

        // Re-enter manual ON before the scheduled start; at the scheduled
        // boundary the override must clear and the schedule takes over.
        controller.SetManualAlternateOverride(true);
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 11, 59), push.AsDelegate()));
        Assert.True(controller.IsAlternateActive);
        Assert.True(await controller.EvaluateAsync(settings, Make(2026, 11, 9, 12, 0), push.AsDelegate()));
        Assert.Null(controller.ManualAlternateOverride);   // boundary crossing clears it
        Assert.True(controller.IsAlternateActive);          // scheduled window is active
    }

    [Fact]
    public void FactoryDefaults_SpeedScheduleOff_AndGoldensUnaffected()
    {
        var factory = new TorrentSettings();
        Assert.False(factory.SpeedScheduleEnabled);
        Assert.Equal(0, factory.AlternateOverallDownloadLimitBytes);
        Assert.Equal(0, factory.AlternateOverallUploadLimitBytes);
        Assert.Equal(9 * 60, factory.SpeedScheduleStartMinutes);
        Assert.Equal(17 * 60, factory.SpeedScheduleEndMinutes);
        Assert.Equal(TorrentWeekdayMask.All, factory.SpeedScheduleDays);

        var (dl, ul) = TorrentSpeedScheduleEvaluator.ResolveEffectiveOverallLimits(factory, false);
        Assert.Equal(0, dl);
        Assert.Equal(0, ul);
        // Engine restart / new-torrents detectors must not see these keys.
        Assert.DoesNotContain(nameof(TorrentSettings.SpeedScheduleEnabled),
            TorrentNewTorrentsScopeDetector.NewTorrentsKeys);
        Assert.DoesNotContain(nameof(TorrentSettings.SpeedScheduleEnabled),
            TorrentEngineRestartDetector.EngineRestartKeys);
    }

    [Fact]
    public void Resets_RestoreFactory_PerKeyAndSection()
    {
        var working = WeekdayNineToFive();
        working.SpeedScheduleEnabled = true;

        Assert.True(TorrentSettingsResets.TryResetSetting(working,
            nameof(TorrentSettings.SpeedScheduleEnabled)));
        Assert.False(working.SpeedScheduleEnabled);

        // Section reset restores all six.
        working.SpeedScheduleEnabled = true;
        working.SpeedScheduleStartMinutes = 123;
        working.SpeedScheduleEndMinutes = 456;
        working.SpeedScheduleDays = TorrentWeekdayMask.Monday | TorrentWeekdayMask.Friday;
        var section = TorrentSettingsResets.SectionKeys["speed"];
        foreach (var key in section)
        {
            Assert.True(TorrentSettingsResets.TryResetSetting(working, key), key);
        }
        Assert.False(working.SpeedScheduleEnabled);
        Assert.Equal(9 * 60, working.SpeedScheduleStartMinutes);
        Assert.Equal(17 * 60, working.SpeedScheduleEndMinutes);
        Assert.Equal(TorrentWeekdayMask.All, working.SpeedScheduleDays);
    }
}
