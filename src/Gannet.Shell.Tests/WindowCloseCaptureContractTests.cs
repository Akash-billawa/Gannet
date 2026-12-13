using System;
using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class WindowCloseCaptureContractTests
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
    public void FileInfoDialog_CaptionClose_RoutesToCancelHandler()
    {
        var xaml = ShellSource("FileInfoDialog.xaml");
        var captionSection = ExtractSection(xaml, "Style=\"{StaticResource ModalCloseButtonStyle}\"", "</Button>");

        Assert.Contains("Click=\"OnCancelClick\"", captionSection, StringComparison.Ordinal);
        Assert.Contains("IsCancel=\"True\"", captionSection, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_OnClosing_HonorsMainCaptionClose()
    {
        var src = ShellSource("MainWindow.xaml.cs");

        var onClosing = ExtractSection(src, "private void OnClosing(", "AudioExtractHost.AudioExtractRequested -=");
        Assert.Contains("_closeFromMainCaption", onClosing, StringComparison.Ordinal);
        Assert.Contains("!fromMainCaption", onClosing, StringComparison.Ordinal);

        var onCloseCaption = ExtractSection(src, "private void OnCloseCaptionClick(", "private void OnSourceInitialized(");
        Assert.Contains("_closeFromMainCaption = true;", onCloseCaption, StringComparison.Ordinal);
        Assert.Contains("Close();", onCloseCaption, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_TrayHide_ClosesTrackedModelessTip()
    {
        var src = ShellSource("MainWindow.xaml.cs");

        var showTipOfDay = ExtractSection(src, "private void ShowTipOfDay(", "private void OnOpenVideoCapture(");
        Assert.Contains("_tipDialog = dialog;", showTipOfDay, StringComparison.Ordinal);
        Assert.Contains("dialog.Show();", showTipOfDay, StringComparison.Ordinal);

        const string helperCall = "CloseTrackedTipDialog();";
        var first = src.IndexOf(helperCall, StringComparison.Ordinal);
        Assert.True(first >= 0, "Expected first CloseTrackedTipDialog(); call.");
        var second = src.IndexOf(helperCall, first + helperCall.Length, StringComparison.Ordinal);
        Assert.True(second > first, "Expected at least two CloseTrackedTipDialog(); calls.");

        var onClosing = ExtractSection(src, "private void OnClosing(", "AudioExtractHost.AudioExtractRequested -=");
        Assert.Contains(helperCall, onClosing, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureUrl_OuterCatch_RequeuesBegunCapture()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var captureUrl = ExtractSection(src, "internal void CaptureUrl(CaptureItem item)", "private void OpenStandaloneCapture(");

        Assert.Contains("began = true;", captureUrl, StringComparison.Ordinal);
        Assert.Contains("catch (Exception ex)", captureUrl, StringComparison.Ordinal);
        Assert.Contains("FailCurrentCapture(item)", captureUrl, StringComparison.Ordinal);
        Assert.Contains("StatusLine.Text", captureUrl, StringComparison.Ordinal);

        var normalised = captureUrl.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.DoesNotContain("catch\n        {", normalised, StringComparison.Ordinal);
    }
}
