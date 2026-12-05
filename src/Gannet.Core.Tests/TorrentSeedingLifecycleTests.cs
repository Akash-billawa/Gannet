using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.68 - two-stage completion events, seeded-goal actions and the
// zero-completed-size ratio guard (ShareRatioSeedCriteria.cc:52-62).
public sealed class TorrentSeedingLifecycleTests
{
    static TorrentSeedingLifecycle.Transition Stage1() => TorrentSeedingLifecycle.EvaluateTransition(
        wasPayloadComplete: false,
        isCurrentlyActiveInAria2: true,
        isAria2SeederFlag: true,
        completedBytes: 614_400,
        totalBytes: 614_400,
        aria2ReportedComplete: false,
        goalAction: TorrentWhenGoalReachedAction.StopAndKeepInList);

    // ---- Stage 1: onBtDownloadComplete --------------------------------------

    [Fact]
    public void PayloadCompleteWhileSeeding_FiresFirstStageAndLabelsSeeding()
    {
        var t = Stage1();
        Assert.True(t.FirePayloadCompleteNow);
        Assert.True(t.IsSeeding);
        Assert.False(t.FireSeedingCompleteNow);
        Assert.False(t.ShouldRemoveRowKeepFiles);
    }

    [Fact]
    public void PayloadCompleteIsIdempotentAcrossRepeatedEvents()
    {
        var t = TorrentSeedingLifecycle.EvaluateTransition(
            wasPayloadComplete: true, true, true, 614_400, 614_400, false,
            TorrentWhenGoalReachedAction.StopAndKeepInList);
        Assert.False(t.FirePayloadCompleteNow);
        Assert.True(t.IsSeeding); // still seeding, row stays open
    }

    // ---- Stage 2: onDownloadComplete ----------------------------------------

    [Fact]
    public void SeedingOver_FiresSecondStage_StopKeepInList()
    {
        var t = TorrentSeedingLifecycle.EvaluateTransition(
            wasPayloadComplete: true, false, false, 614_400, 614_400, true,
            TorrentWhenGoalReachedAction.StopAndKeepInList);
        Assert.False(t.FirePayloadCompleteNow);
        Assert.True(t.FireSeedingCompleteNow);
        Assert.False(t.ShouldRemoveRowKeepFiles); // row stays in downloads.json
    }

    [Fact]
    public void SeedingOver_FiresSecondStage_RemoveRowKeepFiles()
    {
        var t = TorrentSeedingLifecycle.EvaluateTransition(
            wasPayloadComplete: true, false, false, 614_400, 614_400, true,
            TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles);
        Assert.True(t.FireSeedingCompleteNow);
        Assert.True(t.ShouldRemoveRowKeepFiles);
    }

    [Fact]
    public void DontSeedJob_NoRemovalEvenIfActionConfigured()
    {
        var t = TorrentSeedingLifecycle.EvaluateTransition(
            wasPayloadComplete: true, false, false, 614_400, 614_400, true,
            TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles,
            seedingWasConfigured: false);
        Assert.True(t.FireSeedingCompleteNow);
        Assert.False(t.ShouldRemoveRowKeepFiles);
    }

    [Fact]
    public void LaggingSeederFlagWithSeedingGoal_StaysSeeding()
    {
        // aria2 published onBtDownloadComplete before tellStatus.seeder flipped.
        var transition = TorrentCompletionDecision.OnPayloadComplete(
            payloadVerified: true, seeder: false, seederKnown: true, seedingConfigured: true);
        Assert.Equal(TorrentCompletionTransition.StaySeeding, transition);
        // No seeding goal configured: the lagging flag still means "done".
        Assert.Equal(TorrentCompletionTransition.MarkCompleted,
            TorrentCompletionDecision.OnPayloadComplete(true, false, true, false));
    }

    // ---- Ratio guard ---------------------------------------------------------

    [Fact]
    public void NothingComplete_CountsAsRatioGoalMet_NoDivideByZero()
    {
        Assert.True(TorrentSeedingLifecycle.IsRatioGoalMet(0, 0, 2.0));
        Assert.True(TorrentSeedingLifecycle.IsRatioGoalMet(999, 0, 2.0));
        var ratio = TorrentSeedingLifecycle.ComputeShareRatio(0, 0);
        Assert.Equal(0.0, ratio);
        Assert.False(double.IsNaN(ratio) || double.IsInfinity(ratio));
    }

    [Fact]
    public void CrossSessionUploadedBytes_DivideByCompletedSize()
    {
        const long prior = 300_000, current = 900_000, completed = 600_000;
        var ratio = TorrentSeedingLifecycle.ComputeShareRatio(prior + current, completed);
        Assert.Equal(2.0, ratio, 9);
        Assert.True(TorrentSeedingLifecycle.IsRatioGoalMet(prior + current, completed, 2.0));
        Assert.False(TorrentSeedingLifecycle.IsRatioGoalMet(prior + current, completed, 2.01));
    }

    // ---- Action routing / apply scope ---------------------------------------

    [Theory]
    [InlineData(TorrentCompletionAction.StopAndKeep, TorrentWhenGoalReachedAction.StopAndKeepInList)]
    [InlineData(TorrentCompletionAction.RemoveAndKeepFiles, TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles)]
    public void PersistedCompletionAction_MapsToGoalAction(
        TorrentCompletionAction persisted, TorrentWhenGoalReachedAction expected)
        => Assert.Equal(expected, persisted.ToGoalAction());

    [Fact]
    public void GoalActionSetting_IsGannetScoped_NeitherF1NorF2()
    {
        var spec = Assert.Single(TorrentSettingsCatalog.All,
            s => s.Key == nameof(TorrentSettings.SeedCompletionAction));
        Assert.Equal(TorrentApplyScope.NewTorrents, spec.Scope);
        Assert.DoesNotContain(nameof(TorrentSettings.SeedCompletionAction),
            TorrentEngineRestartDetector.EngineRestartKeys);
    }
}
