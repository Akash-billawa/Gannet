using System;
using System.IO;
using Gannet.Core.CommandLine;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class TipOfDayStartupTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Gannet.sln not found above " + AppContext.BaseDirectory);
    }

    private static string ShellSource(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src", "Gannet.Shell", relativePath));

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Start marker not found: {startMarker}");
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"End marker not found: {endMarker}");
        return source[start..end];
    }

    [Fact]
    public void MainWindow_StartupTip_IsDeferredAtApplicationIdle_WithAllGuards()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var startupBlock = ExtractSection(src, "FirstRunSetup();", "UpdateIntegrationStatus();");

        Assert.Contains("Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle", startupBlock, StringComparison.Ordinal);
        Assert.Contains("ShowTipOfDay(modal: false);", startupBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowTipOfDay();", startupBlock, StringComparison.Ordinal);

        const string hiddenGuard = "!_backgroundStartupHidden";
        var firstHidden = startupBlock.IndexOf(hiddenGuard, StringComparison.Ordinal);
        Assert.True(firstHidden >= 0, "Expected outer !_backgroundStartupHidden guard in startup tip block.");
        var secondHidden = startupBlock.IndexOf(hiddenGuard, firstHidden + hiddenGuard.Length, StringComparison.Ordinal);
        Assert.True(secondHidden > firstHidden, "Expected inner !_backgroundStartupHidden guard in startup tip block.");

        var idleStart = startupBlock.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle", StringComparison.Ordinal);
        var callbackSection = startupBlock[idleStart..];
        Assert.Contains("!App.StartupHasDownloadRequest", callbackSection, StringComparison.Ordinal);
        Assert.Contains("!_startupDownloadIntake", callbackSection, StringComparison.Ordinal);
        Assert.Contains("_smokeUrl is null", callbackSection, StringComparison.Ordinal);
        Assert.Contains("_smokeQueueUrls is null", callbackSection, StringComparison.Ordinal);
        Assert.Contains("_smokeScheduleReport is null", callbackSection, StringComparison.Ordinal);
        Assert.Contains("!IsFileInfoOpen()", callbackSection, StringComparison.Ordinal);

        var fileInfoCheck = ExtractSection(src, "private static bool IsFileInfoOpen()", "private void SetBasketIntakeBlocked(");
        Assert.Contains("Application.Current.Windows.OfType<FileInfoDialog>().Any(w => w.IsVisible)", fileInfoCheck, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_ShowTipOfDay_UsesNonModalShowForStartup_AndModalShowDialogForHelpMenu()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var tipSection = ExtractSection(src, "private void OnTipOfDay(", "private void OnOpenVideoCapture(");

        Assert.Contains("ShowTipOfDay();", tipSection, StringComparison.Ordinal);
        Assert.Contains("private void ShowTipOfDay(bool modal = true)", tipSection, StringComparison.Ordinal);
        Assert.Contains("Owner = this", tipSection, StringComparison.Ordinal);
        Assert.Contains("dialog.ShowDialog();", tipSection, StringComparison.Ordinal);
        Assert.Contains("dialog.Show();", tipSection, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_DownloadIntakeEntryPoints_MarkStartupIntakeFlag_WithoutMarkingUiDialog()
    {
        var src = ShellSource("MainWindow.xaml.cs");

        var handleCli = ExtractSection(src, "internal async void HandleCliCommand(", "ShowFromTray();");
        Assert.Contains("_startupDownloadIntake = true;", handleCli, StringComparison.Ordinal);

        var captureUrl = ExtractSection(src, "internal void CaptureUrl(CaptureItem item)", "if (_settings.ShowStartDialog)");
        Assert.Contains("_startupDownloadIntake = true;", captureUrl, StringComparison.Ordinal);

        var captureMedia = ExtractSection(src, "internal async void CaptureMedia(IReadOnlyList<CaptureItem> items", "foreach (var item in items)");
        Assert.Contains("_startupDownloadIntake = true;", captureMedia, StringComparison.Ordinal);

        var openFileInfo = ExtractSection(src, "private FileInfoDialog? OpenFileInfoDialog(", "private async void RunFileInfoResult(");
        Assert.DoesNotContain("_startupDownloadIntake", openFileInfo, StringComparison.Ordinal);
    }

    [Fact]
    public void App_OnStartup_ExposesAndSetsStartupHasDownloadRequest()
    {
        var src = ShellSource("App.xaml.cs");
        Assert.Contains("internal static bool StartupHasDownloadRequest { get; private set; }", src, StringComparison.Ordinal);

        var startupHead = ExtractSection(src, "var cliArgs = IdmCliArgs.Parse(e.Args);", "bool testModeRequested = false;");
        Assert.Contains("StartupHasDownloadRequest = cliArgs.HasCli && cliArgs.DownloadUrl is not null;", startupHead, StringComparison.Ordinal);
    }

    [Fact]
    public void IdmCliArgs_Parse_DownloadSwitch_SetsHasCliAndDownloadUrl()
    {
        var parsed = IdmCliArgs.Parse(new[] { "/d", "http://127.0.0.1:8080/sample.zip" });

        Assert.True(parsed.IsValid);
        Assert.True(parsed.HasCli);
        Assert.Equal("http://127.0.0.1:8080/sample.zip", parsed.DownloadUrl);
    }

    [Fact]
    public void IdmCliArgs_Parse_StartQueueOnly_LeavesDownloadUrlNull()
    {
        var parsed = IdmCliArgs.Parse(new[] { "/s" });

        Assert.True(parsed.IsValid);
        Assert.True(parsed.HasCli);
        Assert.True(parsed.StartQueue);
        Assert.Null(parsed.DownloadUrl);
    }

    [Fact]
    public void TipOfTheDayDialog_CloseButtons_WireOnCloseClickHandler_ForNonModalStartup()
    {
        var xaml = ShellSource("TipOfTheDayDialog.xaml");
        var captionCloseSection = ExtractSection(xaml, "Style=\"{StaticResource ModalCloseButtonStyle}\"", "</Button>");
        Assert.Contains("Click=\"OnClose\"", captionCloseSection, StringComparison.Ordinal);

        var footerCloseSection = ExtractSection(xaml, "Content=\"{DynamicResource loc.close}\"", "/>");
        Assert.Contains("Click=\"OnClose\"", footerCloseSection, StringComparison.Ordinal);
        Assert.Contains("IsCancel=\"True\"", footerCloseSection, StringComparison.Ordinal);

        var codeBehind = ShellSource("TipOfTheDayDialog.xaml.cs");
        var onCloseSection = ExtractSection(codeBehind, "private void OnClose(", "protected override void OnClosed(");
        Assert.Contains("Commit();", onCloseSection, StringComparison.Ordinal);
        Assert.Contains("Close();", onCloseSection, StringComparison.Ordinal);
    }

    [Fact]
    public void App_OnStartup_ChangelogPrompt_IsGatedAgainstBackgroundLaunch()
    {
        var src = ShellSource("App.xaml.cs");
        var changelogSection = ExtractSection(src, "if (!SmokeMode && !Gannet.Core.Engine.ProfileRoot.TestModeEnabled", "ChangelogPrompt.TryShow(");

        Assert.Contains("!BackgroundLaunch", changelogSection, StringComparison.Ordinal);
    }
}
