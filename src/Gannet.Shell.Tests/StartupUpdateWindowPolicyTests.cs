using Gannet.Core.Updates;
using Gannet.Shell.Services;
using Xunit;

namespace Gannet.Shell.Tests;

// FF-0012: the startup automatic check may only open the Updates window on a
// real foreground launch that found a signed update.
public class StartupUpdateWindowPolicyTests
{
    [Fact]
    public void ForegroundLaunchWithAvailableUpdate_ShowsTheWindow()
        => Assert.True(StartupUpdateWindowPolicy.ShouldShow(
            false, false, false, false, false, UpdateCheckOutcome.UpdateAvailable));

    [Fact]
    public void SmokeHarnessReplay_StaysSilent()
        => Assert.False(StartupUpdateWindowPolicy.ShouldShow(
            true, false, false, false, false, UpdateCheckOutcome.UpdateAvailable));

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void SuppressedLaunchKinds_StaySilent(bool smokeMode, bool testMode, bool backgroundLaunch,
        bool startupHasDownloadRequest)
        => Assert.False(StartupUpdateWindowPolicy.ShouldShow(
            false, smokeMode, testMode, backgroundLaunch, startupHasDownloadRequest,
            UpdateCheckOutcome.UpdateAvailable));

    [Theory]
    [InlineData(UpdateCheckOutcome.UpToDate)]
    [InlineData(UpdateCheckOutcome.Snoozed)]
    [InlineData(UpdateCheckOutcome.Failed)]
    [InlineData(UpdateCheckOutcome.Disabled)]
    public void NonUpdateOutcomes_StaySilent(UpdateCheckOutcome outcome)
        => Assert.False(StartupUpdateWindowPolicy.ShouldShow(
            false, false, false, false, false, outcome));
}
