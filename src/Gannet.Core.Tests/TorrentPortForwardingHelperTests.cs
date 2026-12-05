using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.46 (Feature F5 / A5, spec pages 2, 4, 7, 8, 17): pins the exact
// contract of the fixed-port router-forwarding helper - the exact string,
// the clamp rule, the raw-text parse path, and Fixed-mode visibility.
public sealed class TorrentPortForwardingHelperTests
{
    [Fact]
    public void DefaultFixedPorts_6881_6881_ReturnsExactString()
    {
        Assert.Equal("Forward TCP 6881 and UDP 6881 on your router",
            TorrentPortForwardingHelper.FormatFixedPortForwardingNote(6881, 6881));
    }

    [Fact]
    public void DistinctCustomPorts_51413_51414_ReturnsExactString()
    {
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.FormatFixedPortForwardingNote(51413, 51414));
    }

    [Fact]
    public void OutOfRangePorts_AreClamped_1024_To_65535()
    {
        Assert.Equal(1024, TorrentPortForwardingHelper.ClampPort(0));
        Assert.Equal(1024, TorrentPortForwardingHelper.ClampPort(1));
        Assert.Equal(1024, TorrentPortForwardingHelper.ClampPort(1023));
        Assert.Equal(65535, TorrentPortForwardingHelper.ClampPort(65536));
        Assert.Equal(65535, TorrentPortForwardingHelper.ClampPort(99999));
        Assert.Equal(1024, TorrentPortForwardingHelper.ClampPort(-5));
        Assert.Equal(1024, TorrentPortForwardingHelper.ClampPort(int.MinValue));
        Assert.Equal(65535, TorrentPortForwardingHelper.ClampPort(int.MaxValue));
        Assert.Equal(2048, TorrentPortForwardingHelper.ClampPort(2048));
        // Clamping is applied through the note formatter as well.
        Assert.Equal("Forward TCP 1024 and UDP 65535 on your router",
            TorrentPortForwardingHelper.FormatFixedPortForwardingNote(100, 70000));
    }

    [Fact]
    public void RawTextParsing_NonNumericOrEmptyInput_FallsBackWithoutThrowing()
    {
        // Valid text parses and clamps.
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("51413", "51414", 6881, 6881));
        // Non-numeric input falls back to the supplied last-valid values.
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("abc", "xyz", 51413, 51414));
        // Empty / whitespace input falls back.
        Assert.Equal("Forward TCP 6881 and UDP 6881 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("", "   ", 6881, 6881));
        Assert.Equal("Forward TCP 6881 and UDP 6881 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote(null, null, 6881, 6881));
        // Parseable but out-of-range values fall back to the last valid ports
        // (they are NOT clamped here - clamping applies to the direct-int path).
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("12", "70000", 51413, 51414));
        // Mixed: one side valid, one side garbage - each side resolves independently.
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("51413", "zzz", 51413, 51414));
        Assert.Equal("Forward TCP 51413 and UDP 51414 on your router",
            TorrentPortForwardingHelper.TryFormatFixedPortForwardingNote("zzz", "51414", 51413, 51414));
    }

    [Fact]
    public void ModeVisibilityRule_RangeHidden_FixedVisible()
    {
        Assert.True(TorrentPortForwardingHelper.IsFixedPortMode(TorrentPortMode.Fixed));
        Assert.False(TorrentPortForwardingHelper.IsFixedPortMode(TorrentPortMode.Range));
    }
}
