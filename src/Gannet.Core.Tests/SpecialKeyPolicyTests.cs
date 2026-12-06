using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class SpecialKeyPolicyTests
{
    [Theory]
    [InlineData("ctrl", "ctrl")]
    [InlineData("CTRL", "ctrl")]
    [InlineData(" Control ", "ctrl")]
    [InlineData("control", "ctrl")]
    [InlineData("Cmd", "ctrl")]
    [InlineData("META", "ctrl")]
    [InlineData("command", "ctrl")]
    [InlineData("shift", "shift")]
    [InlineData(" Shift ", "shift")]
    [InlineData("alt", "alt")]
    [InlineData("Option", "alt")]
    [InlineData("ALT ", "alt")]
    [InlineData("", "none")]
    [InlineData(null, "none")]
    [InlineData("off", "none")]
    [InlineData("disabled", "none")]
    [InlineData("bogus", "none")]
    [InlineData("not-a-modifier", "none")]
    public void Normalize_CanonicalizesOrTurnsUnknownIntoNone(string? raw, string expected)
        => Assert.Equal(expected, SpecialKeyPolicy.Normalize(raw));

    [Fact]
    public void Resolve_KeepsForceAndPreventDistinct()
    {
        Assert.Equal(("ctrl", "alt"), SpecialKeyPolicy.Resolve("CTRL", "alt"));
        Assert.Equal(("shift", "alt"), SpecialKeyPolicy.Resolve("SHIFT", "Alt"));
        Assert.Equal(("ctrl", "none"), SpecialKeyPolicy.Resolve("ctrl", "CONTROL"));
        Assert.Equal(("none", "alt"), SpecialKeyPolicy.Resolve("none", "alt"));
        Assert.Equal(("none", "none"), SpecialKeyPolicy.Resolve("none", "none"));
    }

    [Fact]
    public void IsValidConfiguration_RequiresDistinctOrOff()
    {
        Assert.True(SpecialKeyPolicy.IsValidConfiguration("ctrl", "alt"));
        Assert.True(SpecialKeyPolicy.IsValidConfiguration("none", "none"));
        Assert.True(SpecialKeyPolicy.IsValidConfiguration("shift", "none"));
        Assert.False(SpecialKeyPolicy.IsValidConfiguration("alt", "ALT"));
        Assert.False(SpecialKeyPolicy.IsValidConfiguration("ctrl", "Meta"));
    }

    [Fact]
    public void Decide_GivesPreventPriorityOverForce()
    {
        Assert.Equal(SpecialKeyAction.Prevent,
            SpecialKeyPolicy.Decide(ctrl: true, shift: false, alt: true, forceRaw: "ctrl", preventRaw: "alt"));
    }

    [Fact]
    public void Decide_ForceRunsAfterPrevent()
    {
        Assert.Equal(SpecialKeyAction.Force,
            SpecialKeyPolicy.Decide(ctrl: true, shift: false, alt: false, forceRaw: "ctrl", preventRaw: "alt"));
        Assert.Equal(SpecialKeyAction.Force,
            SpecialKeyPolicy.Decide(ctrl: false, shift: true, alt: false, forceRaw: "SHIFT", preventRaw: "alt"));
    }

    [Fact]
    public void Decide_DefaultWhenNoConfiguredModifierMatches()
    {
        Assert.Equal(SpecialKeyAction.Default,
            SpecialKeyPolicy.Decide(ctrl: false, shift: true, alt: false, forceRaw: "ctrl", preventRaw: "alt"));
        Assert.Equal(SpecialKeyAction.Default,
            SpecialKeyPolicy.Decide(ctrl: true, shift: false, alt: false, forceRaw: "shift", preventRaw: "none"));
    }

    [Fact]
    public void Decide_TreatsMetaAsCtrlForTheCtrlAction()
    {
        Assert.Equal(SpecialKeyAction.Force,
            SpecialKeyPolicy.Decide(ctrl: true, shift: false, alt: false, forceRaw: "cmd", preventRaw: "alt"));
    }

    [Fact]
    public void CorruptStoredPair_MatchesTheDialogRule()
    {
        Assert.Equal(("shift", "none"), SpecialKeyPolicy.Resolve("shift", "shift"));
        Assert.Equal(SpecialKeyAction.Force,
            SpecialKeyPolicy.Decide(ctrl: false, shift: true, alt: false, forceRaw: "shift", preventRaw: "shift"));
    }

    [Fact]
    public void TheShippedDefaults_AreCtrlForceAndAltPrevent()
    {
        Assert.Equal("ctrl", SpecialKeyPolicy.DefaultForce);
        Assert.Equal("alt", SpecialKeyPolicy.DefaultPrevent);
    }
}
