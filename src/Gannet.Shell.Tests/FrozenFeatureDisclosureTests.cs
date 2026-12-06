using System;
using System.IO;
using System.Linq;
using Gannet.Core.Health;
using Gannet.Core.PiecePriority;
using Gannet.Core.SwarmRecovery;
using Gannet.Shell.ViewModels;
using Xunit;

namespace Gannet.Shell.Tests;

// Slice 8 frozen-boundary locks: the Balance, Health, Piece and Swarm panel
// view models expose their frozen honest-limits disclosures verbatim and the
// corresponding panel code-behind binds HonestLimitsText.Text to _vm.HonestLimits.
public sealed class FrozenFeatureDisclosureTests
{
    [SkippableFact]
    public void BalancePanelViewModel_HonestLimits_ExposesFrozenDisclosureVerbatim()
    {
        var vm = new BalancePanelViewModel();

        const string expected =
            "Gannet-side inference only; no individual peer control. aria2 exposes no RPC to ban, disconnect, " +
            "or force-choke a specific peer, and no peer RTT. Signals are the Observer's narrow keys only " +
            "(numSeeders, connections, uploadSpeed, downloadSpeed, active count) — no getPeers, no bitfield, " +
            "no new polling. Seed ratio and balance are Gannet derivations, not swarm truth. Unknown signals " +
            "mean reduced or no monitoring, never Healthy. Torrent engine slot only.";

        Assert.Equal(expected, vm.HonestLimits);
        Assert.Contains("no individual peer control", vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains("force-choke", vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains("no peer RTT", vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains("no getPeers, no bitfield, no new polling", vm.HonestLimits, StringComparison.Ordinal);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "BalancePanel.xaml.cs");
        Assert.Contains("HonestLimitsText.Text = _vm.HonestLimits;", codeBehind, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void HealthPanelViewModel_HonestLimits_ExposesFrozenDisclosureVerbatim()
    {
        var vm = new HealthPanelViewModel();

        Assert.Equal(
            HealthFacts.ScoreDisclosure + " " + HealthFacts.HonestLimitsDisclosure,
            vm.HonestLimits);
        Assert.Contains(HealthFacts.ScoreDisclosure, vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains(HealthFacts.HonestLimitsDisclosure, vm.HonestLimits, StringComparison.Ordinal);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "HealthPanel.xaml.cs");
        Assert.Contains("HonestLimitsText.Text = _vm.HonestLimits;", codeBehind, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void PiecePanelViewModel_HonestLimits_ExposesFrozenDisclosureVerbatim()
    {
        var vm = new PiecePanelViewModel();

        Assert.Equal(
            PieceFacts.HonestLimitsDisclosure + " " + PieceFacts.SequentialDeferredDisclosure,
            vm.HonestLimits);
        Assert.Contains(PieceFacts.HonestLimitsDisclosure, vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains(PieceFacts.SequentialDeferredDisclosure, vm.HonestLimits, StringComparison.Ordinal);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "PiecePanel.xaml.cs");
        Assert.Contains("HonestLimitsText.Text = _vm.HonestLimits;", codeBehind, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SwarmPanelViewModel_HonestLimits_ExposesFrozenDisclosureVerbatim()
    {
        var vm = new SwarmPanelViewModel();

        Assert.Equal(
            SwarmFacts.HonestLimitsDisclosure + " " + SwarmFacts.DhtAdvisory,
            vm.HonestLimits);
        Assert.Contains(SwarmFacts.HonestLimitsDisclosure, vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains(SwarmFacts.DhtAdvisory, vm.HonestLimits, StringComparison.Ordinal);
        Assert.Equal(SwarmFacts.DhtAdvisory, vm.DhtAdvisory);
        Assert.Equal(SwarmFacts.PexLsdAdvisory, vm.PexLsdAdvisory);

        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml.cs");
        Assert.Contains("HonestLimitsText.Text = _vm.HonestLimits;", codeBehind, StringComparison.Ordinal);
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
