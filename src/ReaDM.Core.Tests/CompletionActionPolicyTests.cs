using ReaDM.Core.Engine;
using Xunit;

namespace ReaDM.Core.Tests;

// TASK 0.4 / Test D - consequential-action delivery policy, pinned by tests.
// For each action: is it idempotent, is it safely retryable, what happens if
// execution succeeds but the delivery ack is lost (crash), and what a restart
// does. The dispatcher skips at-most-once actions whose record already has an
// attempt recorded (Attempts > 1); these tests pin the predicates and the
// outbox transitions that feed that decision.
[Collection("CompletionOutbox")]
public sealed class CompletionActionPolicyTests : IDisposable
{
    private readonly string _dir;

    public CompletionActionPolicyTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "completion-policy-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        CompletionOutbox.ResetForTesting(Path.Combine(_dir, "outbox.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void Policy_ClassifiesAllSixActions()
    {
        Assert.False(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.CompletionDialog));
        Assert.False(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.CompletionExtras));
        Assert.False(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.GrabberOfflineRewrite));
        Assert.True(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.AfterDownloadOpen));
        Assert.True(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.QuotaRegister));
        Assert.True(CompletionActionPolicy.IsAtMostOnce(CompletionActionType.ShutdownOnCompletion));

        Assert.True(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.CompletionDialog));
        Assert.True(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.CompletionExtras));
        Assert.True(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.GrabberOfflineRewrite));
        Assert.False(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.AfterDownloadOpen));
        Assert.False(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.QuotaRegister));
        Assert.False(CompletionActionPolicy.IsSafeToRetry(CompletionActionType.ShutdownOnCompletion));

        foreach (CompletionActionType type in Enum.GetValues<CompletionActionType>())
        {
            Assert.False(string.IsNullOrWhiteSpace(CompletionActionPolicy.Describe(type)));
        }
    }

    // Test D matrix: crash after execution, before the delivery ack, per action.
    // At-most-once actions must NOT be re-executed on the recovery claim; their
    // Attempts ends above 1 - the dispatcher's skip condition.
    [Theory]
    [InlineData(CompletionActionType.AfterDownloadOpen, true)]
    [InlineData(CompletionActionType.QuotaRegister, true)]
    [InlineData(CompletionActionType.ShutdownOnCompletion, true)]
    [InlineData(CompletionActionType.CompletionDialog, false)]
    [InlineData(CompletionActionType.CompletionExtras, false)]
    [InlineData(CompletionActionType.GrabberOfflineRewrite, false)]
    public void CrashAfterExecution_BeforeAck_RecoveryDecisionMatchesPolicy(CompletionActionType action, bool expectSuppressedOnRetry)
    {
        const string row = "row-policy";
        CompletionOutbox.EnqueuePayloadComplete(row, "infohash-policy", "cycle-policy",
            new List<CompletionActionType> { action });

        var firstClaim = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
        Assert.NotNull(firstClaim);
        Assert.Equal(1, firstClaim!.Attempts);
        // Handler ran; process died before MarkDelivered. (No MarkDelivered here.)

        // Crash recovery: the stale Processing lease expires after 2 minutes.
        var leaseExpiry = firstClaim.LastAttemptUtc!.Value.AddMinutes(2).AddSeconds(1);
        var recoveredClaim = CompletionOutbox.TryClaim(leaseExpiry);
        Assert.NotNull(recoveredClaim);
        Assert.Equal(2, recoveredClaim!.Attempts);

        // The dispatcher's skip decision inputs:
        var wouldSuppress = CompletionActionPolicy.IsAtMostOnce(recoveredClaim.ActionType) && recoveredClaim.Attempts > 1;
        Assert.Equal(expectSuppressedOnRetry, wouldSuppress);
    }

    // Quota specifically: a second credit of the same cycle is exactly what the
    // at-most-once policy prevents. Pin the arithmetic pathway the dispatcher
    // relies on: after one delivered claim the record is terminal and never
    // claimed again.
    [Fact]
    public void QuotaRegister_DeliveryIsTerminal_NeverClaimedAgain()
    {
        const string row = "row-quota";
        CompletionOutbox.EnqueuePayloadComplete(row, "infohash-quota", "cycle-quota",
            new List<CompletionActionType> { CompletionActionType.QuotaRegister });

        Assert.NotNull(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow));
        CompletionOutbox.MarkDelivered(
            CompletionOutbox.Load().Single(a => a.ActionType == CompletionActionType.QuotaRegister).Id);

        Assert.Null(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(CompletionActionStatus.Delivered,
            CompletionOutbox.Load().Single().Status);
    }

    // Shutdown specifically: delivery closes the record; a restart never re-arms.
    [Fact]
    public void ShutdownOnCompletion_DeliveryClosesTheRecord()
    {
        const string row = "row-shutdown";
        CompletionOutbox.EnqueuePayloadComplete(row, "infohash-shutdown", "cycle-shutdown",
            new List<CompletionActionType> { CompletionActionType.ShutdownOnCompletion });

        Assert.NotNull(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow));
        CompletionOutbox.MarkDelivered(
            CompletionOutbox.Load().Single(a => a.ActionType == CompletionActionType.ShutdownOnCompletion).Id);

        Assert.Null(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow.AddDays(365)));
    }

    // AfterDownloadOpen specifically: after a crash with an uncertain outcome,
    // the retry claim carries attempts=2 and the policy suppresses re-execution.
    [Fact]
    public void AfterDownloadOpen_UncertainOutcome_SuppressesReexecution()
    {
        const string row = "row-open";
        CompletionOutbox.EnqueuePayloadComplete(row, "infohash-open", "cycle-open",
            new List<CompletionActionType> { CompletionActionType.AfterDownloadOpen });

        var claim = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow)!;
        Assert.Equal(1, claim.Attempts);
        // Simulate crash + lease expiry.
        var retry = CompletionOutbox.TryClaim(claim.LastAttemptUtc!.Value.AddMinutes(3));
        Assert.NotNull(retry);
        Assert.True(retry!.Attempts > 1);
        Assert.True(CompletionActionPolicy.IsAtMostOnce(retry.ActionType));
        // Dispatcher would not execute; it closes the record instead.
        CompletionOutbox.MarkDelivered(retry.Id);
        Assert.Null(CompletionOutbox.TryClaim(DateTimeOffset.UtcNow.AddDays(30)));
    }

    // Extras specifically: sound/AV/timestamp may re-run once after a crash;
    // completion must not be blocked on them.
    [Fact]
    public void CompletionExtras_AtLeastOnce_ReexecutesOnRecovery()
    {
        const string row = "row-extras";
        CompletionOutbox.EnqueuePayloadComplete(row, "infohash-extras", "cycle-extras",
            new List<CompletionActionType> { CompletionActionType.CompletionExtras });

        var claim = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow)!;
        var retry = CompletionOutbox.TryClaim(claim.LastAttemptUtc!.Value.AddMinutes(3));
        Assert.NotNull(retry);
        Assert.False(CompletionActionPolicy.IsAtMostOnce(retry!.ActionType));
        Assert.True(retry.Attempts >= 2);
    }
}


