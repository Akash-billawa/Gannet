using System;
using System.IO;
using Gannet.Core.PiecePriority;
using Gannet.Shell.ViewModels;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.87 residual (F6 / AD-87-01 / R-87-11): the panel's third selector item
// must visibly identify the HeadTail head-heavy approximation and pass that
// intent to the host. No third PieceMode and no strict-sequential claim.
public sealed class SequentialApproximationUiTests
{
    [SkippableFact]
    public void ViewModel_DefaultsToNoApproximation()
    {
        var vm = new PiecePanelViewModel();
        Assert.False(vm.SequentialApproximation);
        Assert.Equal(PieceMode.RarestFirst, vm.Mode);
        Assert.Contains("no strict ascending form", vm.HonestLimits,
            StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Panel_HasSequentialApproximationNote()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        Assert.Contains("AutomationId=\"PieceSequentialNote\"", xaml);
        Assert.Contains("Visibility=\"Collapsed\"", xaml);
        Assert.Contains("sequential-deferred-head-heavy-approximation", xaml);
    }

    [SkippableFact]
    public void Panel_PassesApproximationIntentToHost()
    {
        var code = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml.cs");
        Assert.Contains("var approximation = selection >= 2;", code);
        Assert.Contains("ApplyMode(_gid, info?.FileSize, mode, info?.IsPrivate ?? false, approximation)", code);
        Assert.Contains("EngageAndApply(_gid, EngagementSource.PanelToggle, _vm.Mode,", code);
        Assert.Contains("This is not a true sequential download", code);
    }

    [SkippableFact]
    public void RowBadges_RaisePropertyChanged()
    {
        var row = new DownloadRow();
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.PieceModeBadgeText = "HeadTail (approx)";
        row.HealthBadgeText = "92 excellent";

        Assert.Contains("PieceModeBadgeText", changed);
        Assert.Contains("HealthBadgeText", changed);
        Assert.Equal("HeadTail (approx)", row.PieceModeBadgeText);
        Assert.Equal("92 excellent", row.HealthBadgeText);
    }

    [SkippableFact]
    public void Badge_DistinguishesApproximation()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("\"HeadTail (approx)\"", settings);
        Assert.Contains("PiecePriorityBadgeHook", settings);

        var manager = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("PiecePriorityBadgeHook = SetPiecePriorityBadge", manager);
        Assert.Contains("row.PieceModeBadgeText = text", manager);
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
