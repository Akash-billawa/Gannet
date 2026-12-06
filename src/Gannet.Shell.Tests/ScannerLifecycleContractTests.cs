using System;
using System.IO;
using Gannet.Core.Scanner;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Reproduction and regression contract tests for Batch 1 scanner lifecycle
/// and quarantine correctness (defects 1-5).
/// </summary>
public class ScannerLifecycleContractTests
{
    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected marker '{startMarker}'.");
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected end marker '{endMarker}' after '{startMarker}'.");
        return source[start..end];
    }

    [Fact]
    public void ScannerHost_OnRowFinished_GuardsOnCompletedState()
    {
        var source = File.ReadAllText(ShellSourcePath("ScannerHost.cs"));
        var block = ExtractSection(source, "private void OnRowFinished(DownloadRow row)", "private void OnScanRequested");

        Assert.Contains("DownloadState.Completed", block, StringComparison.Ordinal);

        var guardIndex = block.IndexOf("DownloadState.Completed", StringComparison.Ordinal);
        var completionIndex = block.IndexOf("_service.OnCompletion(", StringComparison.Ordinal);
        Assert.True(completionIndex > guardIndex, "OnRowFinished must guard on DownloadState.Completed before calling _service.OnCompletion.");
    }

    [Fact]
    public void MainWindow_OnOpenScanner_PassesFileNameTextNotAria2Gid()
    {
        var source = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var block = ExtractSection(source, "private void OnOpenScanner(", "private async void OnOpenPicker(");

        Assert.Contains("FileNameText", block, StringComparison.Ordinal);
        Assert.DoesNotContain("Aria2Gid", block, StringComparison.Ordinal);
        Assert.Contains("new Gannet.Shell.Views.ScannerPanel(", block, StringComparison.Ordinal);
    }

    [Fact]
    public void DownloadManager_RunScannerProcessAsync_UsesScannerTimeoutProviderWithoutHardcodedLiteral()
    {
        var source = File.ReadAllText(ShellSourcePath("DownloadManager.cs"));
        Assert.Contains("public static Func<int>? ScannerTimeoutProvider;", source, StringComparison.Ordinal);

        var hostSource = File.ReadAllText(ShellSourcePath("ScannerHost.cs"));
        Assert.Contains("DownloadManager.ScannerTimeoutProvider", hostSource, StringComparison.Ordinal);
        Assert.Contains("ScanTimeoutMs", hostSource, StringComparison.Ordinal);

        var runBlock = ExtractSection(source, "RunScannerProcessAsync(", "ApplyScannerFileActionAsync(");
        Assert.Contains("ScannerTimeoutProvider", runBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("TimeSpan.FromMilliseconds(300000)", runBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void ScannerPanel_AndViewModel_UseQuarantineFilePathForRestore()
    {
        var vmSource = File.ReadAllText(ShellSourcePath(Path.Combine("ViewModels", "ScannerPanelViewModel.cs")));
        Assert.Contains("QuarantineFilePath", vmSource, StringComparison.Ordinal);

        var panelSource = File.ReadAllText(ShellSourcePath(Path.Combine("Views", "ScannerPanel.xaml.cs")));
        var refreshBlock = ExtractSection(panelSource, "private void Refresh()", "private void OnToggleMaster(");
        Assert.Contains("LastActionResult", refreshBlock, StringComparison.Ordinal);
        Assert.Contains("FileAction.Quarantine", refreshBlock, StringComparison.Ordinal);
        Assert.Contains("DestinationPath", refreshBlock, StringComparison.Ordinal);
        Assert.Contains("QuarantineFilePath", refreshBlock, StringComparison.Ordinal);

        var restoreBlock = ExtractSection(panelSource, "private void OnRestore(", "private void OnCaptionClose(");
        Assert.Contains("QuarantineFilePath", restoreBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("QuarantineStatusText.Text ==", restoreBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("RequestRestore(_torrentId, QuarantineStatusText.Text", restoreBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void ScannerService_OptInUsesPassedIdentifier_AndUnapprovedDoesNotAutoQuarantine()
    {
        var cfg = new ScannerConfig(
            MasterEnabled: true,
            ScanOnCompletion: true,
            ScannerType: ScannerType.Defender,
            AutoQuarantine: true);

        using var svc = new ScannerService(cfg, defenderResolver: () => null);
        var now = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

        const string approvedFile = "approved-download.iso";
        const string unapprovedFile = "unapproved-download.iso";

        Assert.False(svc.IsApproved(approvedFile));
        Assert.False(svc.IsApproved(unapprovedFile));

        svc.RecordOptIn(approvedFile, now);
        Assert.True(svc.IsApproved(approvedFile));
        Assert.False(svc.IsApproved(unapprovedFile));

        svc.RecordScanResult(new ScanObservation(
            unapprovedFile,
            @"C:\downloads\" + unapprovedFile,
            ScanResult.ThreatDetected,
            2,
            new[] { "TestThreat" },
            now), now);

        Assert.Null(svc.LastActionResult);
        Assert.Equal(0, svc.ActionRequestCount);
    }
}
