#nullable enable
using Xunit;

namespace Gannet.Installer.Tests;

public sealed class MainWindowUpdateRetryTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Gannet.sln from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void UpdateLockedAppsGuidance_HasExactExpectedText()
    {
        Assert.Equal(
            "Close apps you opened from Gannet (PowerPoint, PDF or media viewers), then click Retry.",
            MainWindow.UpdateLockedAppsGuidance);
    }

    [Theory]
    [InlineData("ERR_INTERRUPTED_UPGRADE", "anything", true)]
    [InlineData("ERR_INSTALL_APP_RUNNING", null, true)]
    [InlineData(null, @"Access to the path 'C:\x' is denied.", true)]
    [InlineData("ERR_VERIFY_FAILED", "verification reported failures", false)]
    [InlineData(null, null, false)]
    [InlineData("ERR_NO_LAYOUT", "no usable layout", false)]
    public void IsLockRelatedUpdateFailure_ClassifiesCodesAndMessages(
        string? failureCode,
        string? message,
        bool expected)
    {
        Assert.Equal(expected, MainWindow.IsLockRelatedUpdateFailure(failureCode, message));
    }

    [Fact]
    public void SourceWiring_UpdateContextRetryAndFailureGuidanceAreWired()
    {
        var codePath = Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "MainWindow.xaml.cs");
        var codeText = File.ReadAllText(codePath);

        Assert.Contains(
            "_updateContext = (fromVersion, toVersion, restart, reportPath);",
            codeText,
            StringComparison.Ordinal);

        var primaryStart = codeText.IndexOf("private void OnPrimaryResultClick(", StringComparison.Ordinal);
        Assert.True(primaryStart >= 0);
        var retryStart = codeText.IndexOf("else if (label == \"Retry\")", primaryStart, StringComparison.Ordinal);
        Assert.True(retryStart > primaryStart);
        var nextBranch = codeText.IndexOf("else if (label == \"Restart Windows\")", retryStart, StringComparison.Ordinal);
        Assert.True(nextBranch > retryStart);
        var retrySection = codeText.Substring(retryStart, nextBranch - retryStart);
        Assert.Contains(
            "RunUpdateInstallAsync(update.FromVersion, update.ToVersion, update.Restart, update.ReportPath)",
            retrySection,
            StringComparison.Ordinal);
        Assert.Contains("ShowReady()", retrySection, StringComparison.Ordinal);

        var runUpdateStart = codeText.IndexOf("internal async void RunUpdateInstallAsync(", StringComparison.Ordinal);
        Assert.True(runUpdateStart >= 0);
        var onInstallStart = codeText.IndexOf("private async void OnInstallClick(", runUpdateStart, StringComparison.Ordinal);
        Assert.True(onInstallStart > runUpdateStart);
        var runUpdateSection = codeText.Substring(runUpdateStart, onInstallStart - runUpdateStart);
        var guidanceIdx = runUpdateSection.IndexOf("UpdateLockedAppsGuidance", StringComparison.Ordinal);
        var classifierIdx = runUpdateSection.IndexOf("IsLockRelatedUpdateFailure(", StringComparison.Ordinal);
        Assert.True(classifierIdx >= 0 && guidanceIdx > classifierIdx,
            "Failure branch in RunUpdateInstallAsync must pass UpdateLockedAppsGuidance through IsLockRelatedUpdateFailure.");
    }
}
