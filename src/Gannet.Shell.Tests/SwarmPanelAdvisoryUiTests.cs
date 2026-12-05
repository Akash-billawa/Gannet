using System;
using System.IO;
using System.Linq;
using Gannet.Core.SwarmRecovery;
using Gannet.Shell.ViewModels;
using Xunit;

namespace Gannet.Shell.Tests;

// TASK 0.88 (F2 Slice 7): source-text and view-model pins proving the host
// calls AdvisePexLsd once per stall episode, the panel/VM surface both
// disclosures, and no DHT rotation or per-torrent PEX/LSD toggle exists.
public sealed class SwarmPanelAdvisoryUiTests
{
    [SkippableFact]
    public void SwarmRecoveryHost_CallsAdvisePexLsdWithPerTorrentEdgeGuard()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "SwarmRecoveryHost.cs");
        Assert.Contains("var evaluation = _service.OnObserverSnapshot(", host, StringComparison.Ordinal);
        Assert.Contains("if (evaluation.IsStalled)", host, StringComparison.Ordinal);
        Assert.Contains("_advisedPexLsd.Add(obs.Gid)", host, StringComparison.Ordinal);
        Assert.Contains("_service.AdvisePexLsd(obs.Gid, now)", host, StringComparison.Ordinal);
        Assert.Contains("_advisedPexLsd.Remove(obs.Gid)", host, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SwarmPanelViewModel_SurfacesBothDisclosuresWhenStalled()
    {
        var vm = new SwarmPanelViewModel();
        Assert.False(vm.IsLastEvaluationStalled);
        Assert.Equal(string.Empty, vm.StallAdvisoryText);
        Assert.Equal(SwarmFacts.DhtAdvisory, vm.DhtAdvisory);
        Assert.Equal(SwarmFacts.PexLsdAdvisory, vm.PexLsdAdvisory);
        Assert.Contains("aria2 CANNOT", vm.HonestLimits, StringComparison.Ordinal);
        Assert.Contains("PEX/LSD", vm.HonestLimits, StringComparison.Ordinal);

        vm.StallIndicator = "stalled (heuristic)";
        Assert.True(vm.IsLastEvaluationStalled);
        Assert.Contains(SwarmFacts.DhtAdvisory, vm.StallAdvisoryText, StringComparison.Ordinal);
        Assert.Contains(SwarmFacts.PexLsdAdvisory, vm.StallAdvisoryText, StringComparison.Ordinal);

        vm.StallIndicator = "not stalled";
        Assert.False(vm.IsLastEvaluationStalled);
        Assert.Equal(string.Empty, vm.StallAdvisoryText);
    }

    [SkippableFact]
    public void SwarmPanel_XamlAndViewModel_RenderBothDisclosuresWithoutGlobalOptionToggle()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationProperties.AutomationId=\"SwarmStallAdvisory\"", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding StallAdvisoryText}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding IsLastEvaluationStalled}", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"SwarmHonestLimits\"", xaml, StringComparison.Ordinal);

        var vmSource = ReadRepoFile("src", "Gannet.Shell", "ViewModels", "SwarmPanelViewModel.cs");
        Assert.Contains("SwarmFacts.DhtAdvisory", vmSource, StringComparison.Ordinal);
        Assert.Contains("SwarmFacts.PexLsdAdvisory", vmSource, StringComparison.Ordinal);

        // No DHT rotation / routing-table inspection or per-torrent PEX/LSD toggle.
        var codeBehind = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml.cs");
        var host = ReadRepoFile("src", "Gannet.Shell", "SwarmRecoveryHost.cs");
        foreach (var text in new[] { xaml, codeBehind, vmSource, host })
        {
            Assert.DoesNotContain("enable-peer-exchange", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("bt-enable-lpd", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("dht-bootstrap", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("RotateBootstrap", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("RoutingTable", text, StringComparison.OrdinalIgnoreCase);
        }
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
