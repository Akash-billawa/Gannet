using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gannet.Core.PiecePriority;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.PiecePriority;

// TASK 0.87 (F6 / CR-87-02 / AD-87-01): frozen-boundary regression locks proving
// PieceMode remains strictly { RarestFirst, HeadTail }, strict Sequential is
// disclosed as unavailable in aria2 1.37.0, and the third UI selector stays an approximation.
public sealed class Task087StrictSequentialCannotTests
{
    [SkippableFact]
    public void PieceMode_EnumValues_AreExactlyRarestFirstAndHeadTail()
    {
        var modes = Enum.GetValues<PieceMode>();

        Assert.Equal(new[] { PieceMode.RarestFirst, PieceMode.HeadTail }, modes);
    }

    [SkippableFact]
    public void PieceFacts_Disclosures_StateStrictSequentialIsUnavailableInAria2()
    {
        Assert.Contains("Strict Sequential is not available in aria2 1.37.0",
            PieceFacts.HonestLimitsDisclosure, StringComparison.Ordinal);
        Assert.Contains("labelled head-heavy approximation",
            PieceFacts.HonestLimitsDisclosure, StringComparison.Ordinal);

        Assert.Contains("aria2 1.37.0 has no strict ascending form",
            PieceFacts.SequentialDeferredDisclosure, StringComparison.Ordinal);
        Assert.Contains("labelled head-heavy approximation",
            PieceFacts.SequentialDeferredDisclosure, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void PiecePanel_ThirdSelectorItem_RemainsLabelledApproximationNotThirdPieceMode()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml");
        var selectorMatch = Regex.Match(
            xaml,
            "<ComboBox[^>]*x:Name=\"ModeCombo\"[^>]*>(.*?)</ComboBox>",
            RegexOptions.Singleline);
        Assert.True(selectorMatch.Success, "Expected ModeCombo ComboBox in PiecePanel.xaml");

        var items = Regex.Matches(selectorMatch.Groups[1].Value, "<ComboBoxItem\\b[^>]*/>");
        Assert.Equal(3, items.Count);
        Assert.Contains("loc.rarestfirst-default", items[0].Value, StringComparison.Ordinal);
        Assert.Contains("loc.headtail", items[1].Value, StringComparison.Ordinal);
        Assert.Contains("loc.sequential-deferred-head-heavy-approximation", items[2].Value, StringComparison.Ordinal);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml.cs");
        Assert.Contains("var approximation = selection >= 2;", codeBehind, StringComparison.Ordinal);
        Assert.Contains("var mode = (PieceMode)Math.Min(selection, 1);", codeBehind, StringComparison.Ordinal);

        var uiPin = ReadRepoFile("src", "Gannet.Shell.Tests", "SequentialApproximationUiTests.cs");
        Assert.Contains("public sealed class SequentialApproximationUiTests", uiPin, StringComparison.Ordinal);
        Assert.Contains("Panel_HasSequentialApproximationNote", uiPin, StringComparison.Ordinal);
        Assert.Contains("Panel_PassesApproximationIntentToHost", uiPin, StringComparison.Ordinal);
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
