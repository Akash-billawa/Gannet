using System;
using System.Collections.Generic;
using Gannet.Core.Health;
using Gannet.Shell.ViewModels;
using Xunit;

namespace Gannet.Shell.Tests;

public class HealthPieceAnalyticsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void UpdatePiece_NoEngine_ReportsNoBackgroundRetry()
    {
        var vm = new HealthPanelViewModel();

        vm.UpdatePiece(null);

        Assert.Contains("No live torrent engine", vm.PieceAvailability);
        Assert.Contains("No background retry", vm.PieceDetail);
    }

    [Fact]
    public void UpdatePiece_ReadError_ExplainsWhyPeerDataWasUnavailable()
    {
        var vm = new HealthPanelViewModel();
        var result = new PieceAvailabilityResult(
            "t-orion", new Dictionary<int, int>(), 0, T0,
            HealthFacts.AvailabilityDisclosure)
        {
            TotalPieces = 64,
            ReadError = "This torrent is complete; aria2 no longer reports peer piece maps."
        };

        vm.UpdatePiece(result);

        Assert.Contains("torrent is complete", vm.PieceAvailability);
        Assert.Contains("no background poll", vm.PieceDetail);
    }

    [Fact]
    public void UpdatePiece_NoPeers_ReportsHonestEmptyRead()
    {
        var vm = new HealthPanelViewModel();
        var result = new PieceAvailabilityResult(
            "t-orion", new Dictionary<int, int>(), 0, T0,
            HealthFacts.AvailabilityDisclosure) { TotalPieces = 32 };

        vm.UpdatePiece(result);

        Assert.Contains("No connected peers", vm.PieceAvailability);
        Assert.Contains("no peer piece maps", vm.PieceDetail);
    }

    [Fact]
    public void UpdatePiece_SummarizesSparseCountsAndDistribution()
    {
        var vm = new HealthPanelViewModel();
        var result = new PieceAvailabilityResult(
            "t-orion",
            new Dictionary<int, int> { [0] = 2, [1] = 2, [7] = 1 },
            3,
            T0,
            HealthFacts.AvailabilityDisclosure) { TotalPieces = 8 };

        vm.UpdatePiece(result);

        Assert.Contains("3 peers", vm.PieceAvailability);
        Assert.Contains("3/8 pieces", vm.PieceAvailability);
        Assert.Contains("5 missing", vm.PieceAvailability);
        Assert.Contains("max 2 copies", vm.PieceAvailability);
        Assert.Contains("1 copy: 1 piece", vm.PieceDetail);
        Assert.Contains("2 copies: 2 pieces", vm.PieceDetail);
    }

    [Fact]
    public void UpdatePiece_UsesSingularWordingForOnePeerAndOneCopy()
    {
        var vm = new HealthPanelViewModel();
        var result = new PieceAvailabilityResult(
            "t-orion", new Dictionary<int, int> { [0] = 1 }, 1, T0,
            HealthFacts.AvailabilityDisclosure) { TotalPieces = 1 };

        vm.UpdatePiece(result);

        Assert.Contains("1 peer", vm.PieceAvailability);
        Assert.Contains("max 1 copy", vm.PieceAvailability);
        Assert.DoesNotContain("1 peers", vm.PieceAvailability);
        Assert.DoesNotContain("1 copies", vm.PieceAvailability);
    }

    [Fact]
    public void UpdatePiece_NoPieceMaps_DoesNotClaimCoverage()
    {
        var vm = new HealthPanelViewModel();
        var result = new PieceAvailabilityResult(
            "t-orion", new Dictionary<int, int>(), 2, T0,
            HealthFacts.AvailabilityDisclosure) { TotalPieces = 8 };

        vm.UpdatePiece(result);

        Assert.Contains("0/8 pieces", vm.PieceAvailability);
        Assert.Contains("no piece maps", vm.PieceDetail);
    }
}
