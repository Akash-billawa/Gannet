using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.42 (Feature F1 / A1): pins the "force check-integrity on resume"
// decision. An unclean engine child exit (or app crash) forces verification
// on the next resume even when ReverifyExistingData is Off; a normal Off
// resume does not verify; existing data with OnResume/Always verifies.
public sealed class ReverifyDecisionTests
{
    [Fact]
    public void UncleanLatch_ForcesVerification_EvenWhenOff()
    {
        Assert.True(ReverifyDecision.ShouldVerify(TorrentVerificationMode.Off, dataExistsOnDisk: true, forceVerifyLatch: true));
        Assert.True(ReverifyDecision.ShouldVerify(TorrentVerificationMode.Off, dataExistsOnDisk: false, forceVerifyLatch: true));
    }

    [Fact]
    public void OffMode_ExistingData_WithoutLatch_NoVerification()
    {
        Assert.False(ReverifyDecision.ShouldVerify(TorrentVerificationMode.Off, dataExistsOnDisk: true, forceVerifyLatch: false));
    }

    [Fact]
    public void OnResume_ExistingData_Verifies()
    {
        Assert.True(ReverifyDecision.ShouldVerify(TorrentVerificationMode.OnResume, dataExistsOnDisk: true, forceVerifyLatch: false));
    }

    [Fact]
    public void OnResume_FreshDownload_NoVerification()
    {
        // Nothing on disk to verify.
        Assert.False(ReverifyDecision.ShouldVerify(TorrentVerificationMode.OnResume, dataExistsOnDisk: false, forceVerifyLatch: false));
    }

    [Fact]
    public void Always_ExistingData_Verifies()
    {
        Assert.True(ReverifyDecision.ShouldVerify(TorrentVerificationMode.Always, dataExistsOnDisk: true, forceVerifyLatch: false));
    }
}
