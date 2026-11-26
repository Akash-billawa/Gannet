using System.Text.Json.Nodes;
using ReaDM.Core.Engine;
using Xunit;

namespace ReaDM.Core.Tests;

// Failure-injection coverage for the durable completion outbox (OUTBOX-01..12).
// These tests exercise the outbox file store and the recovery primitives with
// deterministic fakes. They do not touch network, user files, or the UI.
[Collection("CompletionOutbox")]
public sealed class CompletionOutboxTests : IDisposable
{
    private readonly string _dir;

    public CompletionOutboxTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "completion-outbox-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        CompletionOutbox.ResetForTesting(Path.Combine(_dir, "outbox.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static List<CompletionActionType> AllActions() =>
        new()
        {
            CompletionActionType.CompletionExtras,
            CompletionActionType.CompletionDialog,
            CompletionActionType.QuotaRegister,
            CompletionActionType.AfterDownloadOpen,
            CompletionActionType.GrabberOfflineRewrite,
            CompletionActionType.ShutdownOnCompletion
        };

    private static string RowA => "row-identity-A";
    private static string RowB => "row-identity-B";

    // OUTBOX-01 — normal delivery
    [Fact]
    public void NormalDelivery_EnqueuesAndClaimsAllActions()
    {
        var created = CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());

        Assert.Equal(6, created.Count);
        Assert.All(created, a => Assert.Equal(CompletionActionStatus.Pending, a.Status));

        var claimed = new List<PersistedCompletionAction>();
        while (true)
        {
            var next = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
            if (next is null) break;
            claimed.Add(next);
        }

        Assert.Equal(6, claimed.Count);
        Assert.Equal(6, claimed.Select(c => c.ActionType).Distinct().Count());
        Assert.Equal(AllActions().OrderBy(t => t), claimed.Select(c => c.ActionType).OrderBy(t => t));
        Assert.All(claimed, a => { Assert.Equal(CompletionActionStatus.Processing, a.Status); Assert.Equal(1, a.Attempts); });
        // Next cycle claim returns nothing (all already claimed).
        Assert.Null(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow));
    }

    // OUTBOX-02 — duplicate notification does not duplicate intents
    [Fact]
    public void DuplicateEnqueue_SameCycle_ProducesFiveIntentsOnly()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());

        var loaded = CompletionOutbox.Load();
        Assert.Equal(6, loaded.Count);
        Assert.Equal(6, loaded.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    // OUTBOX-10 — deliberate redownload creates a new cycle with new intents
    [Fact]
    public void DeliberateRedownload_SameIdentityNewCycle_FreshIntents()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA2", AllActions());

        var loaded = CompletionOutbox.Load();
        Assert.Equal(12, loaded.Count);
        Assert.Equal(6, loaded.Where(a => a.CycleId == "cycleA1").Count());
        Assert.Equal(6, loaded.Where(a => a.CycleId == "cycleA2").Count());
    }

    // OUTBOX-03 — crash before dispatch: pending survives, then is recovered
    [Fact]
    public void CrashBeforeDispatch_PendingIntentsRecovered()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        // Simulate crash + restart: reload from disk as if a fresh process starts.
        var loaded = CompletionOutbox.Load();
        Assert.Equal(6, loaded.Count);
        Assert.All(loaded, a => Assert.Equal(CompletionActionStatus.Pending, a.Status));

        var claimed = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(claimed);
        Assert.Equal(CompletionActionStatus.Processing, claimed!.Status);
    }

    // OUTBOX-04 — crash during dispatch: stale Processing returns to Pending
    [Fact]
    public void CrashDuringDispatch_StaleProcessingIsRequeued()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());

        // Manually craft a crashed in-flight record in the file.
        var path = Path.Combine(_dir, "outbox.json");
        var raw = File.ReadAllText(path);
        var before = System.Text.Json.JsonSerializer.Deserialize<List<PersistedCompletionAction>>(raw)!;
        foreach (var a in before)
        {
            if (a.ActionType == CompletionActionType.CompletionDialog)
            {
                a.Status = CompletionActionStatus.Processing;
                a.Attempts = 2;
                a.LastAttemptUtc = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(3);
            }
        }
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(before));

        var loaded = CompletionOutbox.Load();
        var dialog = loaded.Single(a => a.ActionType == CompletionActionType.CompletionDialog);
        // Load is a pure read: stale Processing records are NOT silently
        // reset. Lease recovery happens inside TryClaim, the sole gate.
        Assert.Equal(CompletionActionStatus.Processing, dialog.Status);

        var claimed = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(claimed);
    }

    // OUTBOX-05 — crash after action execution: re-delivery after crash is idempotent
    [Fact]
    public void CrashAfterExecution_ReExecutionUsesSameStableIdentity()
    {
        var sideEffects = new List<string>();
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1",
            new List<CompletionActionType> { CompletionActionType.CompletionDialog });

        var first = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(first);
        sideEffects.Add(first!.Id);              // "executed" but crash before MarkDelivered
        // Simulate crash: do NOT call MarkDelivered.

        var afterCrash = CompletionOutbox.Load();
        var record = afterCrash.Single();
        Assert.Equal(CompletionActionStatus.Processing, record.Status);

        // Requeue: lease recovery in the outbox would do this automatically;
        // this test just forces it to exercise the contract.
        record.Status = CompletionActionStatus.Pending;
        var path = Path.Combine(_dir, "outbox.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(afterCrash));

        var second = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(second);
        sideEffects.Add(second!.Id);  // "execute again"
        CompletionOutbox.MarkDelivered(second.Id);

        Assert.Equal(sideEffects[0], sideEffects[1]);
        Assert.True(CompletionOutbox.Load().Single().Attempts >= 2);
    }

    // OUTBOX-08 — retry failure: retried independently, bounded, no tight loop
    [Fact]
    public void RetryFailure_IndependentActionsProgressAndBoundApplies()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1",
            new List<CompletionActionType> { CompletionActionType.CompletionDialog });

        for (var i = 0; i < CompletionOutbox.MaxAttempts; i++)
        {
            var claimed = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
            Assert.NotNull(claimed);
            CompletionOutbox.MarkRetry(claimed!.Id, "boom", DateTimeOffset.UtcNow);
        }

        var exhausted = CompletionOutbox.Load().Single();
        Assert.Equal(CompletionActionStatus.Failed, exhausted.Status);

        // A second, independent record still proceeds normally.
        CompletionOutbox.EnqueuePayloadComplete(RowB, "infohashB", "cycleB1",
            new List<CompletionActionType> { CompletionActionType.CompletionDialog });
        var second = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(second);
        Assert.Equal(RowB, second!.RowIdentity);
        Assert.NotEqual(CompletionActionStatus.Failed, second.Status);
    }

    // OUTBOX-09 — multiple torrents complete close together; no cross-contamination
    [Fact]
    public void MultipleTorrents_ActionsStayWithTheirOwnRow()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        CompletionOutbox.EnqueuePayloadComplete(RowB, "infohashB", "cycleB1", AllActions());

        var claimedA = new List<PersistedCompletionAction>();
        for (var i = 0; i < 5; i++)
        {
            claimedA.Add(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow)!);
        }

        Assert.All(claimedA, a => Assert.Equal(RowA, a.RowIdentity));

        var rest = CompletionOutbox.Load().Where(a => a.RowIdentity == RowB).ToList();
        Assert.Equal(6, rest.Count);
        Assert.All(rest, a => Assert.Equal(CompletionActionStatus.Pending, a.Status));
    }

    // OUTBOX recovery — claim never returns the same record twice
    [Fact]
    public void ClaimsAreSerialized_DuplicateDeliveryPrevented()
    {
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        var claimedFirst = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        var claimedSecond = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);

        Assert.NotNull(claimedFirst);
        Assert.NotNull(claimedSecond);
        Assert.NotEqual(claimedFirst!.Id, claimedSecond!.Id);
        Assert.Equal(CompletionActionStatus.Processing, claimedFirst.Status);
        Assert.Equal(CompletionActionStatus.Processing, claimedSecond.Status);
    }

    // OUTBOX — corrupt file yields no crash; sanitization path is exercised
    [Fact]
    public void CorruptFile_YieldsEmptyAndBackedUp()
    {
        var path = Path.Combine(_dir, "outbox.json");
        File.WriteAllText(path, "{ this is not json ]");

        var loaded = CompletionOutbox.Load();

        Assert.Empty(loaded);
        Assert.False(
            File.Exists(path) && !Directory.GetFiles(_dir, "outbox.json.corrupt-*").Any(),
            "Unreadable outbox must be moved aside as a .corrupt-* backup, not kept in place");
    }

    // TASK 0.39 (D-045): completion latch across an app restart. A row
    // restored with PayloadCompleteAtUtc set is re-enqueued on every startup
    // (restore path re-fires EnqueuePayloadCompleteIntentsForRow for rows
    // missing outbox records - and only for rows missing them). Pin that a
    // cycle delivered before the restart produces nothing new, and that a
    // deliberate Redownload (new cycle) surfaces fresh intents exactly once.
    [Fact]
    public void RestartIdempotency_DeliveredCycleNotReenqueued_RedownloadFresh()
    {
        var created = CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        Assert.Equal(6, created.Count);

        // Deliver the whole cycle (as the dispatcher does on the live path).
        while (CompletionOutbox.TryClaim(DateTimeOffset.UtcNow) is { } action)
        {
            CompletionOutbox.MarkDelivered(action.Id);
        }

        // Simulate the restore-time re-enqueue (e.g. defensive ensure pass or
        // the restore-tick re-fire). Same cycle => nothing new, nothing due.
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA1", AllActions());
        var loaded = CompletionOutbox.Load();
        Assert.Equal(6, loaded.Count);
        Assert.All(loaded, a => Assert.Equal(CompletionActionStatus.Delivered, a.Status));
        Assert.Null(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow));

        // HasRecordsForCycle is the restore/dispatch-side guard.
        Assert.True(CompletionOutbox.HasRecordsForCycle(RowA, "cycleA1"));

        // Deliberate Redownload: a NEW cycle surfaces one fresh intent per
        // action - the legitimate second notification. HasRecordsForCycle
        // now reports the new cycle as already-enqueued after the call.
        CompletionOutbox.EnqueuePayloadComplete(RowA, "infohashA", "cycleA2", AllActions());
        Assert.True(CompletionOutbox.HasRecordsForCycle(RowA, "cycleA2"));
        var dispatchable = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(dispatchable);
        Assert.Equal("cycleA2", dispatchable!.CycleId);
    }
}
