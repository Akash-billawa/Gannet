using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.NativeToast;
using Xunit;

namespace Gannet.Shell.Tests;

// F29: the native toast carries four foreground actions and every action is
// validated before the UI executes anything. These are source/DTO contracts:
// the real OS toast cannot be observed on a machine with notifications off.
public sealed class NativeToastActionContractTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private static string ShellSourcePath(string name)
        => Path.Combine(RepoRoot(), "src", "Gannet.Shell", name);

    private static string MainWindowSource() => File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
    private static string AdapterSource() => File.ReadAllText(ShellSourcePath("WinRtToastService.cs"));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("repo root not found");
    }

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, "start marker not found: " + startMarker);
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, "end marker not found: " + endMarker);
        return source[start..end];
    }

    [Fact]
    public void Adapter_EmitsAllFourForegroundActions()
    {
        var src = AdapterSource();
        Assert.Contains("Action(NativeToastFacts.ActionFocus, \"Open in Gannet\"", src, StringComparison.Ordinal);
        Assert.Contains("Action(NativeToastFacts.ActionOpenFile, \"Open File\"", src, StringComparison.Ordinal);
        Assert.Contains("Action(NativeToastFacts.ActionOpenFolder, \"Open Folder\"", src, StringComparison.Ordinal);
        Assert.Contains("Action(NativeToastFacts.ActionDelete, \"Delete\"", src, StringComparison.Ordinal);
        Assert.Contains("activationType='foreground'", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Adapter_ReadsTheActivatedButtonArguments()
    {
        var src = AdapterSource();
        // The desktop Activated event supplies Windows.UI.Notifications
        // ToastActivatedEventArgs.Arguments; the app-model Argument is only a
        // packaged-launch fallback. Casting only to the app-model type silently
        // dropped every button (verified with a live OS click 2026-11-30).
        Assert.Contains("Windows.UI.Notifications.ToastActivatedEventArgs", src, StringComparison.Ordinal);
        Assert.Contains("?.Arguments", src, StringComparison.Ordinal);
        Assert.Contains("ToastNotificationActivatedEventArgs", src, StringComparison.Ordinal);
        Assert.Contains("?.Argument", src, StringComparison.Ordinal);
        // Only ids this run emitted are trusted.
        Assert.Contains("new HashSet<string>(StringComparer.Ordinal) { downloadId }", src, StringComparison.Ordinal);
    }

    [Fact]
    public void Adapter_DeclaresTheProcessAumidAndRootsDisplayedToasts()
    {
        var src = AdapterSource();
        Assert.Contains("SetCurrentProcessExplicitAppUserModelID(_aumid)", src, StringComparison.Ordinal);
        Assert.Contains("_activeToasts[tag] = toast", src, StringComparison.Ordinal);
        // Dismissed/expired toasts must not stay rooted forever.
        Assert.Contains("toast.Dismissed += OnToastDismissed", src, StringComparison.Ordinal);
        Assert.Contains("PruneExpiredToasts();", src, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_DispatchesEveryActionToTheExistingRowCommands()
    {
        var block = ExtractSection(MainWindowSource(),
            "private void OnNativeToastActivation(", "private void OnSoakInvocationRequested(");
        Assert.Contains("NativeToastFacts.ActionOpenFile", block, StringComparison.Ordinal);
        Assert.Contains("OpenCompletedFile(row)", block, StringComparison.Ordinal);
        Assert.Contains("NativeToastFacts.ActionOpenFolder", block, StringComparison.Ordinal);
        Assert.Contains("OpenContainingFolder(row)", block, StringComparison.Ordinal);
        Assert.Contains("NativeToastFacts.ActionDelete", block, StringComparison.Ordinal);
        Assert.Contains("RowDeleteCleanupMode.PayloadAndControlFile", block, StringComparison.Ordinal);
        // Paths never come from the activation string.
        Assert.DoesNotContain("a.DownloadId + ", block, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NativeToastFacts.ActionFocus)]
    [InlineData(NativeToastFacts.ActionOpenFile)]
    [InlineData(NativeToastFacts.ActionOpenFolder)]
    [InlineData(NativeToastFacts.ActionDelete)]
    public void Activation_ParsesEveryAdvertisedAction(string action)
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-1" };
        var parsed = NativeToastFacts.ParseActivation($"action={action}&downloadId=dl-1", known, T0);
        Assert.True(parsed.Valid);
        Assert.Equal("dl-1", parsed.DownloadId);
    }

    [Fact]
    public void Activation_RejectsUnknownActionsAndIds()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "dl-1" };
        Assert.False(NativeToastFacts.ParseActivation("action=execute&downloadId=dl-1", known, T0).Valid);
        Assert.False(NativeToastFacts.ParseActivation("action=openfile&downloadId=dl-2", known, T0).Valid);
        Assert.False(NativeToastFacts.ParseActivation("action=delete", known, T0).Valid);
    }
}
