using System;
using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class BackgroundLaunchContractTests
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
    public void App_OnStartup_SetsBackgroundLaunch_BeforeSingleInstance()
    {
        var src = ShellSource("App.xaml.cs");
        var head = ExtractSection(src, "var cliArgs = IdmCliArgs.Parse(e.Args);", "bool testModeRequested = false;");

        Assert.Contains("BackgroundLaunch =", head, StringComparison.Ordinal);
        Assert.Contains("BackgroundSwitch", head, StringComparison.Ordinal);

        var bgIdx = src.IndexOf("BackgroundLaunch =", StringComparison.Ordinal);
        var singleIdx = src.IndexOf("var single = AcquireSingleInstance", StringComparison.Ordinal);
        Assert.True(bgIdx >= 0 && singleIdx > bgIdx, "BackgroundLaunch must be set before AcquireSingleInstance.");
    }

    [Fact]
    public void MainWindow_Ctor_AppliesHiddenTrio_WhenBackgroundLaunch()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var ctor = ExtractSection(src, "public MainWindow()", "// Durable completion outbox");

        Assert.Contains("if (App.BackgroundLaunch)", ctor, StringComparison.Ordinal);
        Assert.Contains("ShowInTaskbar = false;", ctor, StringComparison.Ordinal);
        Assert.Contains("ShowActivated = false;", ctor, StringComparison.Ordinal);
        Assert.Contains("WindowState = System.Windows.WindowState.Minimized;", ctor, StringComparison.Ordinal);
        Assert.Contains("_backgroundStartupHidden = true;", ctor, StringComparison.Ordinal);
        Assert.Contains("_windowHiddenToTray = true;", ctor, StringComparison.Ordinal);
        Assert.Contains("_deferredDropTarget = true;", ctor, StringComparison.Ordinal);
    }

    [Fact]
    public void OnLoaded_HidesBackgroundStartupWindow_AtEnd()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var tail = ExtractSection(src, "_watchFolderController.Reconfigure();", "private static TorrentRecoveryIntent");

        Assert.Contains("if (_backgroundStartupHidden)", tail, StringComparison.Ordinal);
        Assert.Contains("Hide();", tail, StringComparison.Ordinal);
    }

    [Fact]
    public void ShowFromTray_RevealsAndPresents()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var showFromTray = ExtractSection(src, "internal void ShowFromTray()", "internal void QuitApp");

        Assert.Contains("_backgroundStartupHidden = false;", showFromTray, StringComparison.Ordinal);
        Assert.Contains("ShowInTaskbar = true", showFromTray, StringComparison.Ordinal);
        Assert.Contains("WindowState = System.Windows.WindowState.Normal", showFromTray, StringComparison.Ordinal);
        Assert.Contains("ShowWelcomeSheet();", showFromTray, StringComparison.Ordinal);
        Assert.Contains("ShowDropTarget();", showFromTray, StringComparison.Ordinal);
        Assert.Contains("PresentPendingCrashReport", showFromTray, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupSurfaces_AreGatedWhileHidden()
    {
        var src = ShellSource("MainWindow.xaml.cs");

        var dialogUiSection = ExtractSection(src, "private bool DialogUiEnabled", "public MainWindow()");
        Assert.Contains("!_backgroundStartupHidden", dialogUiSection, StringComparison.Ordinal);

        var tipBlock = ExtractSection(src, "FirstRunSetup();", "UpdateIntegrationStatus();");
        const string hiddenGuard = "!_backgroundStartupHidden";
        var first = tipBlock.IndexOf(hiddenGuard, StringComparison.Ordinal);
        Assert.True(first >= 0, "Expected outer !_backgroundStartupHidden guard in tip startup block.");
        var second = tipBlock.IndexOf(hiddenGuard, first + hiddenGuard.Length, StringComparison.Ordinal);
        Assert.True(second > first, "Expected inner !_backgroundStartupHidden guard in tip startup callback.");

        var firstRun = ExtractSection(src, "private void FirstRunSetup()", "private void ShowWelcomeSheet()");
        Assert.Contains("_deferredWelcomeSheet = true;", firstRun, StringComparison.Ordinal);
        Assert.Contains("ShowWelcomeSheet();", firstRun, StringComparison.Ordinal);
    }

    [Fact]
    public void SecondBackgroundLaunch_PingsWithoutShow_AndSkipsForeground()
    {
        var src = ShellSource("App.xaml.cs");
        var signal = ExtractSection(src, "private static bool SignalRunningInstance", "private static void BringExistingWindowToFront");

        Assert.Contains("backgroundPing", signal, StringComparison.Ordinal);
        Assert.Contains("new { }", signal, StringComparison.Ordinal);
        Assert.Contains("{ action = \"show\" }", signal, StringComparison.Ordinal);
        Assert.Contains("!backgroundPing", signal, StringComparison.Ordinal);
        var foregroundGuard = ExtractSection(signal, "if ((cliArgs is null || !cliArgs.Silent)", "BringExistingWindowToFront();");
        Assert.Contains("!backgroundPing", foregroundGuard, StringComparison.Ordinal);
    }

    [Fact]
    public void SignalRunningInstance_UsesProfileScopedPipe()
    {
        var src = ShellSource("App.xaml.cs");
        var signal = ExtractSection(src, "private static bool SignalRunningInstance", "private static void BringExistingWindowToFront");

        Assert.Contains("CaptureService.PipeName", signal, StringComparison.Ordinal);
        Assert.DoesNotContain("CaptureIpcProtocol.CreateClient", signal, StringComparison.Ordinal);
    }

    [Fact]
    public void StandaloneCapture_RemainsOwnerlessAndTopmost()
    {
        var src = ShellSource("MainWindow.xaml.cs");
        var openFileInfo = ExtractSection(src, "private FileInfoDialog? OpenFileInfoDialog(", "dialog.EagerStartHook");

        Assert.Contains("Owner = standalone ? null : ownerOverride ?? this", openFileInfo, StringComparison.Ordinal);
        Assert.Contains("dialog.IsStandaloneModeless = standalone;", openFileInfo, StringComparison.Ordinal);
        Assert.Contains("WindowStartupLocation.CenterScreen", openFileInfo, StringComparison.Ordinal);
        Assert.Contains("Topmost = true", openFileInfo, StringComparison.Ordinal);
    }
}
