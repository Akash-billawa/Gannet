using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentCompletionDecisionTests
{
    [Fact]
    public void EventA_PayloadVerified_SeederTrue_StaysSeeding()
    {
        Assert.Equal(
            TorrentCompletionTransition.StaySeeding,
            TorrentCompletionDecision.OnPayloadComplete(payloadVerified: true, seeder: true, seederKnown: true));
    }

    [Fact]
    public void EventA_PayloadVerified_SeedingDisabled_SeedsToCompleted()
    {
        Assert.Equal(
            TorrentCompletionTransition.MarkCompleted,
            TorrentCompletionDecision.OnPayloadComplete(payloadVerified: true, seeder: false, seederKnown: true));
    }

    [Fact]
    public void EventA_SeedingStatusUnknown_StaysSeeding_ForLaterReconciliation()
    {
        Assert.Equal(
            TorrentCompletionTransition.StaySeeding,
            TorrentCompletionDecision.OnPayloadComplete(payloadVerified: true, seeder: false, seederKnown: false));
    }

    [Fact]
    public void EventA_PayloadNotVerified_ReportsFailure_NeverCompletes()
    {
        Assert.Equal(
            TorrentCompletionTransition.PayloadVerificationFailed,
            TorrentCompletionDecision.OnPayloadComplete(payloadVerified: false, seeder: true, seederKnown: true));
        Assert.Equal(
            TorrentCompletionTransition.PayloadVerificationFailed,
            TorrentCompletionDecision.OnPayloadComplete(payloadVerified: false, seeder: false, seederKnown: true));
    }

    [Fact]
    public void EventB_PayloadVerified_MarksCompleted_EvenIfPayloadWasAlreadyComplete()
    {
        Assert.Equal(TorrentCompletionTransition.MarkCompleted,
            TorrentCompletionDecision.OnDownloadComplete(payloadVerified: true));
    }

    [Fact]
    public void EventB_PayloadNotVerified_ReportsFailure_NeverCompletes()
    {
        Assert.Equal(TorrentCompletionTransition.PayloadVerificationFailed,
            TorrentCompletionDecision.OnDownloadComplete(payloadVerified: false));
    }
}
