using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public class QuotaResumePolicyTests
{
    // Baseline: a tracked, live, paused row that the quota stopped and that no
    // longer counts against the (now rolled) window.
    private const bool Tracked = true;
    private const bool Present = true;
    private const bool Paused = true;
    private const bool QuotaFree = false;

    [Fact]
    public void QuotaPausedRowResumesWhenTheWindowRolls()
    {
        Assert.True(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: false, isHeld: false, quotaReached: QuotaFree));
    }

    [Fact]
    public void ManualPauseNeverResumes()
    {
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: true, isHeld: false, quotaReached: QuotaFree));

        // Manual wins over every other combination.
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: true, isHeld: true, quotaReached: QuotaFree));
    }

    [Fact]
    public void HeldRowNeverResumes()
    {
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: false, isHeld: true, quotaReached: QuotaFree));
    }

    [Fact]
    public void QuotaStillReachedResumesNothing()
    {
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: false, isHeld: false, quotaReached: true));
    }

    [Fact]
    public void FinishedRowsNeverResume()
    {
        // Running, Completed, Cancelled, Error and Queued rows are all "not
        // paused", so the roll cannot resume any of them.
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, isPaused: false, manualPause: false, isHeld: false,
            quotaReached: QuotaFree));
    }

    [Fact]
    public void UntrackedOrRemovedRowsNeverResume()
    {
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            isTracked: false, Present, Paused, manualPause: false, isHeld: false, quotaReached: QuotaFree));
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, isPresent: false, Paused, manualPause: false, isHeld: false, quotaReached: QuotaFree));
        Assert.False(QuotaResumePolicy.ShouldResumeOnWindowRoll(
            isTracked: false, isPresent: false, Paused, manualPause: false, isHeld: false,
            quotaReached: QuotaFree));
    }

    [Fact]
    public void RepeatedCallsAreDeterministic()
    {
        var first = QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: false, isHeld: false, quotaReached: QuotaFree);
        var second = QuotaResumePolicy.ShouldResumeOnWindowRoll(
            Tracked, Present, Paused, manualPause: false, isHeld: false, quotaReached: QuotaFree);
        Assert.Equal(first, second);
        Assert.True(first);
    }

    [Fact]
    public void ClassifyNamesTheReason()
    {
        Assert.Equal(PauseReason.Manual, QuotaResumePolicy.Classify(true, false, true));
        Assert.Equal(PauseReason.Held, QuotaResumePolicy.Classify(false, true, true));
        Assert.Equal(PauseReason.Manual, QuotaResumePolicy.Classify(true, true, true));
        Assert.Equal(PauseReason.Quota, QuotaResumePolicy.Classify(false, false, true));
        Assert.Equal(PauseReason.None, QuotaResumePolicy.Classify(false, false, false));
    }

    [Fact]
    public void WindowKeyIsInvariantByDefault()
    {
        Assert.Equal("2026-11-06",
            QuotaResumePolicy.WindowKey(new DateTime(2026, 11, 6, 13, 30, 0)));
    }
}
