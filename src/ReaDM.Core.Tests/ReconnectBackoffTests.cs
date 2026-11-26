using ReaDM.Core.Engine;
using Xunit;

namespace ReaDM.Core.Tests;

// TASK 0.4 / Test E - reconnect cadence and repeated-drop semantics. The
// listener's retry ladder is exponential with jitter and parks at one minute
// after 12 failed attempts; the outbox's retry ladder is bounded by
// MaxAttempts and the processing lease requeues crashed claims. Nothing here
// touches the network; the loop itself is driven by the app-run evidence
// captured live (see docs/engineering/HANDOFF-task-0.4.md).
[Collection("CompletionOutbox")]
public sealed class ReconnectBackoffTests
{
    [Fact]
    public void DelayLadder_GrowsExponentiallyThenCaps()
    {
        for (var i = 0; i < 50; i++)
        {
            var d1 = Aria2EngineNotification.DelayForAttempt(1);
            var d2 = Aria2EngineNotification.DelayForAttempt(2);
            var d3 = Aria2EngineNotification.DelayForAttempt(3);
            Assert.InRange(d1.TotalMilliseconds, 160, 240);   // 200 ±20%
            Assert.InRange(d2.TotalMilliseconds, 320, 480);   // 400 ±20%
            Assert.InRange(d3.TotalMilliseconds, 640, 960);   // 800 ±20%
        }

        for (var i = 0; i < 50; i++)
        {
            var d6 = Aria2EngineNotification.DelayForAttempt(6);
            var d11 = Aria2EngineNotification.DelayForAttempt(11);
            Assert.InRange(d6.TotalMilliseconds, 4000, 6000);  // 5s cap ±20%
            Assert.InRange(d11.TotalMilliseconds, 4000, 6000);
        }
    }

    [Fact]
    public void DelayLadder_ParksAtOneMinuteAfterTwelveAttempts()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), Aria2EngineNotification.DelayForAttempt(12));
        Assert.Equal(TimeSpan.FromMinutes(1), Aria2EngineNotification.DelayForAttempt(50));
        Assert.Equal(TimeSpan.FromMinutes(1), Aria2EngineNotification.DelayForAttempt(int.MaxValue));
    }

    [Fact]
    public void NextRetry_BoundedLadder_CapsAndParks()
    {
        var now = DateTimeOffset.UtcNow;
        var expectedCaps = new[] { 2.0, 10.0, 60.0, 300.0, 1800.0 };
        for (var i = 1; i <= 5; i++)
        {
            var next = CompletionOutbox.NextRetry(now, i);
            var delta = (next - now).TotalSeconds;
            var cap = expectedCaps[i - 1];
            Assert.InRange(delta, cap * 0.8, cap * 1.2);
        }
    }

    // Retry cap: after MaxAttempts failures the record parks in Failed and is
    // never claimed again; sibling records continue independently.
    [Fact]
    public void RetryCap_AfterMaxAttempts_RecordIsParkedFailed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "retry-cap-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CompletionOutbox.ResetForTesting(Path.Combine(dir, "outbox.json"));
            CompletionOutbox.EnqueuePayloadComplete("row-cap", "infohash-cap", "cycle-cap",
                new List<CompletionActionType> { CompletionActionType.CompletionExtras });

            for (var i = 0; i < CompletionOutbox.MaxAttempts; i++)
            {
                var claimed = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
                Assert.NotNull(claimed);
                CompletionOutbox.MarkRetry(claimed!.Id, "boom", DateTimeOffset.UtcNow);
            }

            var parked = CompletionOutbox.Load().Single();
            Assert.Equal(CompletionActionStatus.Failed, parked.Status);
            Assert.Null(parked.NextAttemptUtc);
            // Parked records are never handed out again.
            var muchLater = DateTimeOffset.UtcNow.AddDays(30);
            Assert.Null(CompletionOutbox.TryClaim(muchLater));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
            CompletionOutbox.ResetForTesting(Path.Combine(Path.GetTempPath(), "outbox-reset-" + Guid.NewGuid().ToString("N") + ".json"));
        }
    }

    // Repeated drops: a crashed in-flight attempt older than the lease must
    // return to Pending exactly once and never duplicate an intent.
    [Fact]
    public void RepeatedDrops_LeaseRecovery_ReturnsStaleProcessingToPending()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lease-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CompletionOutbox.ResetForTesting(Path.Combine(dir, "outbox.json"));
            CompletionOutbox.EnqueuePayloadComplete("row-lease", "infohash-lease", "cycle-lease",
                new List<CompletionActionType> { CompletionActionType.CompletionDialog });

            var claim = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
            Assert.NotNull(claim);
            Assert.Equal(1, claim!.Attempts);

            // Crash; over time the stale Processing record comes back to Pending.
            var recovered = CompletionOutbox.TryClaim(claim.LastAttemptUtc!.Value.AddMinutes(3));
            Assert.NotNull(recovered);
            Assert.Equal(2, recovered!.Attempts);
            // The same stable identity is re-used, so the side effect is the same action, not a new one.
            Assert.Equal(claim.Id, recovered.Id);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
            CompletionOutbox.ResetForTesting(Path.Combine(Path.GetTempPath(), "outbox-reset-" + Guid.NewGuid().ToString("N") + ".json"));
        }
    }

    // Duplicate intents: the same row/cycle/action tuple, enqueued N times in a
    // burst (as happens when reconnect and poll both recover a completion),
    // yields exactly one record.
    [Fact]
    public void DuplicateIntents_BurstEnqueue_SingleRecord()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dup-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            CompletionOutbox.ResetForTesting(Path.Combine(dir, "outbox.json"));
            for (var i = 0; i < 20; i++)
            {
                CompletionOutbox.EnqueuePayloadComplete("row-dup", "infohash-dup", "cycle-dup",
                    new List<CompletionActionType> { CompletionActionType.CompletionDialog });
            }

            var records = CompletionOutbox.Load();
            Assert.Single(records);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
            CompletionOutbox.ResetForTesting(Path.Combine(Path.GetTempPath(), "outbox-reset-" + Guid.NewGuid().ToString("N") + ".json"));
        }
    }
}


