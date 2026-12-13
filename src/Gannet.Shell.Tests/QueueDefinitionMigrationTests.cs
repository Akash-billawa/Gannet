using System.Text.Json;
using Gannet.Shell;
using Xunit;

namespace Gannet.Shell.Tests;

public class QueueDefinitionMigrationTests
{
    [Fact]
    public void Defaults_PreserveLegacyBehaviour()
    {
        var queue = new QueueDefinition();

        Assert.Equal(127, queue.Days);
        Assert.Equal(30, queue.RetryDelaySeconds);
        Assert.Equal("start", queue.MissedPolicy);
        Assert.False(queue.SchedulePaused);
        Assert.False(queue.KeepAwakeWhileRunning);
        Assert.False(queue.DontRunOnMetered);
        Assert.Equal(0, queue.RetryLimit);
    }

    [Fact]
    public void OldJsonWithoutNewFields_DeserializesWithDefaults()
    {
        const string legacyJson = """
            {
              "Name": "Nightly",
              "IsPeriodic": true,
              "StartTime": "22:00",
              "StopTime": "06:00",
              "PeriodMinutes": 15,
              "RetryLimit": 3,
              "AfterAction": "sleep"
            }
            """;

        var queue = JsonSerializer.Deserialize<QueueDefinition>(legacyJson);

        Assert.NotNull(queue);
        Assert.Equal("Nightly", queue!.Name);
        Assert.True(queue.IsPeriodic);
        Assert.Equal("22:00", queue.StartTime);
        Assert.Equal("06:00", queue.StopTime);
        Assert.Equal(15, queue.PeriodMinutes);
        Assert.Equal(3, queue.RetryLimit);
        Assert.Equal("sleep", queue.AfterAction);

        Assert.Equal(127, queue.Days);
        Assert.Equal(30, queue.RetryDelaySeconds);
        Assert.Equal("start", queue.MissedPolicy);
        Assert.False(queue.SchedulePaused);
        Assert.False(queue.KeepAwakeWhileRunning);
        Assert.False(queue.DontRunOnMetered);
    }

    [Fact]
    public void Clone_CopiesAllFields()
    {
        var original = new QueueDefinition
        {
            Name = "Custom",
            IsPeriodic = true,
            StartTime = "23:15",
            StopTime = "05:45",
            PeriodMinutes = 45,
            RetryLimit = 5,
            AfterAction = "open-file",
            AfterActionFile = "C:\\temp\\done.bat",
            ForceClose = true,
            WakeToStart = false,
            LastStartDay = "2026-12-13",
            Days = 31,
            RetryDelaySeconds = 90,
            MissedPolicy = "skip",
            SchedulePaused = true,
            KeepAwakeWhileRunning = true,
            DontRunOnMetered = true
        };

        var copy = original.Clone();

        Assert.NotSame(original, copy);
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.IsPeriodic, copy.IsPeriodic);
        Assert.Equal(original.StartTime, copy.StartTime);
        Assert.Equal(original.StopTime, copy.StopTime);
        Assert.Equal(original.PeriodMinutes, copy.PeriodMinutes);
        Assert.Equal(original.RetryLimit, copy.RetryLimit);
        Assert.Equal(original.AfterAction, copy.AfterAction);
        Assert.Equal(original.AfterActionFile, copy.AfterActionFile);
        Assert.Equal(original.ForceClose, copy.ForceClose);
        Assert.Equal(original.WakeToStart, copy.WakeToStart);
        Assert.Equal(original.LastStartDay, copy.LastStartDay);
        Assert.Equal(original.Days, copy.Days);
        Assert.Equal(original.RetryDelaySeconds, copy.RetryDelaySeconds);
        Assert.Equal(original.MissedPolicy, copy.MissedPolicy);
        Assert.Equal(original.SchedulePaused, copy.SchedulePaused);
        Assert.Equal(original.KeepAwakeWhileRunning, copy.KeepAwakeWhileRunning);
        Assert.Equal(original.DontRunOnMetered, copy.DontRunOnMetered);
    }
}
