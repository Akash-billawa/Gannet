using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentAddRecoveryGateTests
{
    [Fact]
    public void StartupPassNotFinished_WaitsBeforeAdding()
    {
        Assert.Equal(TorrentAddRecoveryGate.Decision.Wait,
            TorrentAddRecoveryGate.Decide(recoveryPassFinished: false,
                engineAvailable: true, infoHashCollidesWithActive: false));
    }

    [Fact]
    public void FinishedPassWithQuarantinedLegacyRow_AllowsNewMagnet()
    {
        // TASK 0.65 regression: startup reconciliation completed with
        // Completed=false because an old row had no TorrentInfoHash and was
        // quarantined on its own row. That must NOT swallow a new magnet.
        Assert.True(TorrentAddRecoveryGate.AllowsNewAdd(
            recoveryPassFinished: true, engineAvailable: true,
            infoHashCollidesWithActive: false));
    }

    [Fact]
    public void FinishedPassWithQuarantinedLegacyRow_AllowsNewTorrent()
    {
        // Same contract for a new .torrent submission (StreamType=torrent).
        Assert.Equal(TorrentAddRecoveryGate.Decision.Allow,
            TorrentAddRecoveryGate.Decide(true, true, false));
    }

    [Fact]
    public void EngineUnavailable_StillBlocks()
    {
        Assert.Equal(TorrentAddRecoveryGate.Decision.BlockEngineUnavailable,
            TorrentAddRecoveryGate.Decide(recoveryPassFinished: true,
                engineAvailable: false, infoHashCollidesWithActive: false));
        Assert.False(TorrentAddRecoveryGate.AllowsNewAdd(true, false));
    }

    [Fact]
    public void InfoHashStillRecovering_Waits()
    {
        Assert.Equal(TorrentAddRecoveryGate.Decision.Wait,
            TorrentAddRecoveryGate.Decide(recoveryPassFinished: true,
                engineAvailable: true, infoHashCollidesWithActive: true));
    }
}
