using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

public class ScheduleEngineTests
{
    private static (ScheduleEngine Engine, JsonScheduleRepository Repo, RecordingQueueManager Queues,
        FakeTimeProvider Clock, IAtomicJsonStore Store) New(DateTimeOffset at)
    {
        var root = ScheduleTestSupport.NewRoot();
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var repo = new JsonScheduleRepository(store);
        var queues = new RecordingQueueManager();
        var clock = new FakeTimeProvider(at);
        var engine = new ScheduleEngine(repo, queues, timeProvider: clock, timeZone: TimeZoneInfo.Utc);
        return (engine, repo, queues, clock, store);
    }

    [Fact]
    public async Task OneTime_FiresOnceAtExactStart_AndAutoDisables()
    {
        var (engine, _, queues, clock, _) = New(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero));
        await engine.InitializeAsync();
        var queueId = Guid.NewGuid();
        var schedule = new ScheduleDefinition(Guid.NewGuid(), "Once", ScheduleKind.OneTime, queueId, true,
            new TimeOnly(2, 0), null, ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly,
            new DateTimeOffset(2026, 11, 25, 2, 0, 0, TimeSpan.Zero));
        await engine.CreateScheduleAsync(schedule);

        clock.Advance(TimeSpan.FromHours(2));
        await engine.EvaluateNowAsync();
        Assert.Contains(queueId, queues.Started);
        Assert.False(engine.GetSchedules().Single().Enabled);

        clock.Advance(TimeSpan.FromHours(1));
        await engine.EvaluateNowAsync();
        Assert.Single(queues.Started); // never re-fires
    }

    [Fact]
    public async Task Recurring_StartsAtStart_StopsAtStop_AndNeverFiresPostAction()
    {
        var (engine, _, queues, clock, _) = New(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero));
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        guard.AttachToQueueManager(queues);
        await engine.InitializeAsync();

        var queueId = Guid.NewGuid();
        await engine.CreateScheduleAsync(ScheduleTestSupport.Recurring(queueId, "Window", ScheduleDays.EveryDay,
            new TimeOnly(2, 0), new TimeOnly(3, 0)));

        clock.Advance(TimeSpan.FromHours(2));
        await engine.EvaluateNowAsync();
        Assert.Contains(queueId, queues.Started);

        clock.Advance(TimeSpan.FromHours(2)); // 04:00, past stop
        await engine.EvaluateNowAsync();
        Assert.Contains(queueId, queues.Stopped);
        Assert.Equal(PowerCountdownState.Idle, guard.State);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public async Task MissedRunAcrossRestart_NotifyOnly_AndAcknowledgeRunNow()
    {
        var root = ScheduleTestSupport.NewRoot();
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var queues = new RecordingQueueManager();
        var early = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 1, 0, 0, TimeSpan.Zero));
        var first = new ScheduleEngine(new JsonScheduleRepository(store), queues,
            timeProvider: early, timeZone: TimeZoneInfo.Utc);
        await first.InitializeAsync();
        await first.CreateScheduleAsync(ScheduleTestSupport.Recurring(Guid.NewGuid(), "Daily",
            ScheduleDays.EveryDay, new TimeOnly(2, 0), new TimeOnly(3, 0), MissedRunPolicy.NotifyOnly));
        var queueId = first.GetSchedules().Single().QueueId;

        // App restarts at 04:00 with the 02:00 run missed.
        var late = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 4, 0, 0, TimeSpan.Zero));
        var restarted = new ScheduleEngine(new JsonScheduleRepository(store), queues,
            timeProvider: late, timeZone: TimeZoneInfo.Utc);
        MissedRunNotice? noticed = null;
        restarted.MissedRunDetected += (_, n) => noticed = n;
        await restarted.InitializeAsync();

        Assert.NotNull(noticed);
        Assert.Equal(1, noticed!.MissedCount);
        Assert.Contains("Missed 1 scheduled run", noticed.Message);
        Assert.DoesNotContain(queueId, queues.Started); // NotifyOnly never auto-starts

        await restarted.AcknowledgeMissedRunAsync(noticed.Id, runNow: true);
        Assert.Contains(queueId, queues.Started);
        Assert.Empty(restarted.GetPendingMissedRunNotices());
    }

    [Fact]
    public async Task MissedRunSleepWake_WithinWindowOnly_AndNeverStaleShutdown()
    {
        var root = ScheduleTestSupport.NewRoot();
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var queues = new RecordingQueueManager();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 1, 0, 0, TimeSpan.Zero));
        var engine = new ScheduleEngine(new JsonScheduleRepository(store), queues,
            timeProvider: clock, timeZone: TimeZoneInfo.Utc);
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        guard.AttachToQueueManager(queues);
        await engine.InitializeAsync();

        var withinQueue = Guid.NewGuid();
        var outsideQueue = Guid.NewGuid();
        await engine.CreateScheduleAsync(ScheduleTestSupport.Recurring(withinQueue, "Within",
            ScheduleDays.EveryDay, new TimeOnly(2, 0), new TimeOnly(3, 0),
            MissedRunPolicy.StartImmediatelyIfWithinWindow));
        await engine.CreateScheduleAsync(ScheduleTestSupport.Recurring(outsideQueue, "Outside",
            ScheduleDays.EveryDay, new TimeOnly(2, 0), new TimeOnly(3, 0),
            MissedRunPolicy.StartImmediatelyIfWithinWindow));
        // Force the "outside" schedule to use StartImmediately semantics.
        var outside = engine.GetSchedules().Single(s => s.QueueId == outsideQueue);
        await engine.UpdateScheduleAsync(outside with { MissedPolicy = MissedRunPolicy.StartImmediately });

        clock.Advance(TimeSpan.FromHours(3)); // 04:00 — both 02:00 windows already closed
        await engine.NotifySystemResumedAsync();

        Assert.DoesNotContain(withinQueue, queues.Started);
        Assert.Contains(outsideQueue, queues.Started);
        Assert.Equal(2, engine.GetPendingMissedRunNotices().Count);
        Assert.Equal(PowerCountdownState.Idle, guard.State);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public async Task PersistenceRoundTrip_SchedulesEvaluatedUtcAndNotices_WithNonUtcOffset()
    {
        var root = ScheduleTestSupport.NewRoot();
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var repo = new JsonScheduleRepository(store);
        var ist = new DateTimeOffset(2026, 11, 25, 1, 30, 0, TimeSpan.FromHours(5.5));
        var schedule = ScheduleTestSupport.Recurring(Guid.NewGuid(), "IST", ScheduleDays.Weekdays,
            new TimeOnly(9, 0), new TimeOnly(17, 0));
        var notice = new MissedRunNotice(Guid.NewGuid(), schedule.Id, "Missed 1 scheduled run.", 1, ist);
        await repo.SaveAsync(new ScheduleStoreSnapshot(new[] { schedule }, ist, new[] { notice }, 1));

        var loaded = await repo.LoadAsync();
        Assert.Equal(ist, loaded.LastEvaluatedUtc);
        Assert.Single(loaded.Schedules);
        Assert.Equal("IST", loaded.Schedules[0].Name);
        Assert.Single(loaded.PendingMissedRunNotices);
        Assert.Equal(ist, loaded.PendingMissedRunNotices[0].MostRecentSlotUtc);
    }
}
