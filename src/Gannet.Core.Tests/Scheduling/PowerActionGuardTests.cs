using System.Reflection;
using System.Runtime.InteropServices;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

public class PowerActionGuardTests
{
    [Fact]
    public async Task RequestPowerAction_EnforcesSixtySecondFloor()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "test",
            TimeSpan.FromSeconds(5)));
        Assert.Equal(60, guard.RemainingSeconds);
        Assert.Equal(PowerCountdownState.CountingDown, guard.State);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public async Task TicksFromSixtyToZero_ExecutesExactlyOnceAtZero()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "test");

        var observed = new List<int> { guard.RemainingSeconds };
        for (var second = 1; second <= 60; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await guard.TickAsync();
            observed.Add(guard.RemainingSeconds);
            Assert.Equal(second < 60 ? 0 : 1, executor.Calls);
        }
        Assert.Equal(60, observed[0]);
        Assert.Equal(0, observed[^1]);
        Assert.Equal(1, executor.Calls);
        Assert.Equal(PowerCountdownState.Completed, guard.State);
    }

    [Fact]
    public async Task CancelAtOneSecondRemaining_NeverExecutes()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "test");
        clock.Advance(TimeSpan.FromSeconds(59));

        Assert.True(guard.CancelCountdown());
        Assert.False(guard.CancelCountdown()); // second cancel loses the CAS
        await guard.TickAsync(); // a late tick must NOT execute
        clock.Advance(TimeSpan.FromMinutes(5));
        await guard.TickAsync();

        Assert.Equal(0, executor.Calls);
        Assert.Equal(PowerCountdownState.Canceled, guard.State);
    }

    [Fact]
    public async Task CancelAtZeroRace_50Iterations_NeverExecutes()
    {
        for (var i = 0; i < 50; i++)
        {
            var clock = new FakeTimeProvider();
            var executor = new FakeSystemPowerExecutor();
            await using var guard = new PowerActionGuard(clock, executor);
            await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "race");
            clock.Advance(TimeSpan.FromSeconds(60));

            // Cancel wins the single Interlocked gate before any tick can commit.
            Assert.True(guard.CancelCountdown());
            await guard.TickAsync();
            Assert.Equal(0, executor.Calls);
        }
    }

    [Fact]
    public async Task ExecuteImmediately_RunsOnceAndCompletes()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        await guard.RequestPowerActionAsync(PostQueueActionKind.HibernateSystem, "user clicked Proceed");

        var result = await guard.ExecuteImmediatelyAsync();
        Assert.NotNull(result);
        Assert.True(result!.Succeeded);
        Assert.Equal(1, executor.Calls);
        Assert.Equal(PowerCountdownState.Completed, guard.State);
        Assert.Null(await guard.ExecuteImmediatelyAsync()); // dedup
    }

    [Fact]
    public async Task QueueIntegration_NaturalCompletionStartsCountdown_ButFailureOrManualStaysIdle()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        var queues = new RecordingQueueManager();

        await using var armed = new PowerActionGuard(clock, executor);
        armed.AttachToQueueManager(queues);
        queues.Complete(Guid.NewGuid(), PostQueueActionKind.ShutdownSystem);
        Assert.Equal(PowerCountdownState.CountingDown, armed.State);
        Assert.Equal(PostQueueActionKind.ShutdownSystem, armed.PendingAction);

        await using var idle = new PowerActionGuard(clock, executor);
        idle.AttachToQueueManager(queues);
        queues.Complete(Guid.NewGuid(), PostQueueActionKind.None); // suppressed / manual stop
        Assert.Equal(PowerCountdownState.Idle, idle.State);
        Assert.Equal(0, executor.Calls);
    }

    [Fact]
    public void PinvokeAudit_EveryImportIsSystem32Pinned()
    {
        var imports = typeof(WindowsSystemPowerExecutor)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<DllImportAttribute>() is not null)
            .ToArray();
        Assert.NotEmpty(imports);
        foreach (var method in imports)
        {
            var pin = method.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
            Assert.NotNull(pin);
            Assert.Equal(DllImportSearchPath.System32, pin!.Paths);
        }
    }

    [Fact]
    public async Task PreExecuteCheck_False_DoesNotExecute()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        guard.PreExecuteCheck = () => false;

        PowerActionResult? completed = null;
        guard.ActionCompleted += (_, r) => completed = r;

        await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "test");
        var result = await guard.ExecuteImmediatelyAsync();

        Assert.NotNull(result);
        Assert.False(result!.Succeeded);
        Assert.Equal(0, executor.Calls);
        Assert.Equal(PowerCountdownState.Failed, guard.State);
        Assert.Equal(result, completed);
    }

    [Fact]
    public async Task PreExecuteCheck_False_TickPastDeadline_DoesNotExecute()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);
        guard.PreExecuteCheck = () => false;

        PowerActionResult? completed = null;
        guard.ActionCompleted += (_, r) => completed = r;

        await guard.RequestPowerActionAsync(PostQueueActionKind.SleepSystem, "test");
        clock.Advance(TimeSpan.FromSeconds(61));
        await guard.TickAsync();

        Assert.Equal(0, executor.Calls);
        Assert.Equal(PowerCountdownState.Failed, guard.State);
        Assert.NotNull(completed);
        Assert.False(completed!.Succeeded);
    }

    [Fact]
    public async Task RequestAfterCancel_Works()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.SleepSystem, "first"));
        Assert.True(guard.CancelCountdown());
        Assert.Equal(PowerCountdownState.Canceled, guard.State);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "second"));
        Assert.Equal(PowerCountdownState.CountingDown, guard.State);

        var result = await guard.ExecuteImmediatelyAsync();
        Assert.NotNull(result);
        Assert.True(result!.Succeeded);
        Assert.Equal(1, executor.Calls);
        Assert.Equal(new[] { PostQueueActionKind.ShutdownSystem }, executor.Actions.ToArray());
        Assert.Equal(PowerCountdownState.Completed, guard.State);
    }

    [Fact]
    public async Task RequestAfterComplete_Works()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.SleepSystem, "first"));
        var first = await guard.ExecuteImmediatelyAsync();
        Assert.NotNull(first);
        Assert.True(first!.Succeeded);
        Assert.Equal(1, executor.Calls);
        Assert.Equal(PowerCountdownState.Completed, guard.State);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.HibernateSystem, "second"));
        Assert.Equal(PowerCountdownState.CountingDown, guard.State);
        Assert.Equal(PostQueueActionKind.HibernateSystem, guard.PendingAction);
    }

    [Fact]
    public async Task RequestWhileCountingDown_StillRejected()
    {
        var clock = new FakeTimeProvider();
        var executor = new FakeSystemPowerExecutor();
        await using var guard = new PowerActionGuard(clock, executor);

        Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.SleepSystem, "first"));
        Assert.False(await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem, "second"));
        Assert.Equal(PowerCountdownState.CountingDown, guard.State);
        Assert.Equal(PostQueueActionKind.SleepSystem, guard.PendingAction);
    }
}
