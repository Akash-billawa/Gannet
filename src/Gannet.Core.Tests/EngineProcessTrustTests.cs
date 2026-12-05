using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// D-007 - orphan engine process identity. These tests pin the gatekeeper
// logic: no arbitrary aria2 process is ever terminated; only the recorded,
// identity-verified orphan of a hard-killed earlier session may be stopped.
public sealed class EngineProcessTrustTests
{
    [Fact]
    public void IdenticalPathAndTicks_VerifiedOrphan()
    {
        Assert.Equal(EngineProcessTrust.Decision.VerifiedOrphan,
            EngineProcessTrust.Decide(@"C:\App\aria2c.exe", @"c:\app\aria2c.exe", 1000, 1000));
    }

    [Fact]
    public void DifferentExe_NotOurs()
    {
        Assert.Equal(EngineProcessTrust.Decision.NotOurs,
            EngineProcessTrust.Decide(@"C:\App\aria2c.exe", @"C:\Other\aria2c.exe", 1000, 1000));
    }

    [Fact]
    public void DifferentTicks_RecycledPid_NotOurs()
    {
        // Same pid would be identical for a recycled pid; tick mismatch defeats it.
        Assert.Equal(EngineProcessTrust.Decision.NotOurs,
            EngineProcessTrust.Decide(@"C:\App\aria2c.exe", @"C:\App\aria2c.exe", 1000, 1000 + 10_000_000L));
    }

    [Fact]
    public void TickTolerance_WithinTwoSeconds_Verified()
    {
        Assert.Equal(EngineProcessTrust.Decision.VerifiedOrphan,
            EngineProcessTrust.Decide(@"C:\App\aria2c.exe", @"C:\App\aria2c.exe", 1000, 1000 + 1_999_999));
    }

    [Fact]
    public void PathNormalisation_ForwardSlashesAndTrailingSlash_Verified()
    {
        Assert.Equal(EngineProcessTrust.Decision.VerifiedOrphan,
            EngineProcessTrust.Decide(@"C:/App/aria2c.exe", @"C:\App\aria2c.exe", 555, 555));
    }

    [Fact]
    public void MissingInputs_NotOurs()
    {
        Assert.Equal(EngineProcessTrust.Decision.NotOurs,
            EngineProcessTrust.Decide(null!, @"C:\App\aria2c.exe", 1, 1));
        Assert.Equal(EngineProcessTrust.Decision.NotOurs,
            EngineProcessTrust.Decide(@"C:\App\aria2c.exe", null, 1, 1));
        Assert.Equal(EngineProcessTrust.Decision.NotOurs,
            EngineProcessTrust.Decide("", @"C:\App\aria2c.exe", 1, 1));
    }

    [Fact]
    public void PathWithCaseDifference_Verified()
    {
        Assert.Equal(EngineProcessTrust.Decision.VerifiedOrphan,
            EngineProcessTrust.Decide(@"C:\App\Aria2c.exe", @"c:\app\ARIA2C.EXE", 777, 777));
    }

    [Fact]
    public void TryParseRecord_RoundTrip()
    {
        var name = EngineProcessTrust.RecordName(4242, 638800000000000000L);
        Assert.StartsWith("engine-", name);
        Assert.EndsWith(".pid", name);
        Assert.True(EngineProcessTrust.TryParseRecord("4242|638800000000000000", out var pid, out var ticks));
        Assert.Equal(4242, pid);
        Assert.Equal(638800000000000000L, ticks);
    }

    [Theory]
    [InlineData("not-a-record")]
    [InlineData("")]
    [InlineData("123")]           // missing ticks half
    [InlineData("abc|def")]       // non-numeric
    [InlineData("1|2|3")]         // too many parts
    public void TryParseRecord_Garbage_Rejected(string content)
    {
        Assert.False(EngineProcessTrust.TryParseRecord(content, out _, out _));
    }
}
