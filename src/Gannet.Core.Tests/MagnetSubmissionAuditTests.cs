using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class MagnetSubmissionAuditTests
{
    const string V1Magnet = "magnet:?xt=urn:btih:5ac76ae286faea38e1ef1290bf789fd43689e52d&dn=gannet-test-multi&tr=http%3A%2F%2F127.0.0.1%3A18999%2Fannounce";
    const string HybridMagnet = "magnet:?xt=urn:btmh:1220aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa&xt=urn:btih:5ac76ae286faea38e1ef1290bf789fd43689e52d&dn=hybrid";
    const string V2OnlyMagnet = "magnet:?xt=urn:btmh:1220aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa&dn=v2-only";

    [Fact]
    public void V1MagnetProducesDeterministicAuditLine()
    {
        Assert.Equal(
            "magnet-ui-submitted: infohash=5ac76ae286faea38e1ef1290bf789fd43689e52d mode=add-url",
            MagnetSubmissionAudit.Describe(V1Magnet, MagnetSubmissionAudit.AddUrlMode));
    }

    [Fact]
    public void BlockedTorrentRecoveryProducesDistinctMode()
    {
        // Same submission through the same seam, but the torrent-recovery gate
        // refused it: the mode must differ so the log names the blocker.
        Assert.Equal(
            "magnet-ui-submitted: infohash=5ac76ae286faea38e1ef1290bf789fd43689e52d mode=add-url-blocked-torrent-recovery",
            MagnetSubmissionAudit.Describe(V1Magnet, MagnetSubmissionAudit.AddUrlBlockedTorrentRecoveryMode));
    }

    [Fact]
    public void HybridMagnetIsAuditedLikeV1()
    {
        // Hybrid v1+v2 artifacts carry valid v1 capabilities and are fully
        // supported (F4 boundary) - they must not be refused as v2-only.
        Assert.Equal(
            "magnet-ui-submitted: infohash=5ac76ae286faea38e1ef1290bf789fd43689e52d mode=add-url",
            MagnetSubmissionAudit.Describe(HybridMagnet, MagnetSubmissionAudit.AddUrlMode));
    }

    [Fact]
    public void V2OnlyMagnetIsRefusedAndAudited()
    {
        var line = MagnetSubmissionAudit.Describe(V2OnlyMagnet, MagnetSubmissionAudit.AddUrlMode);
        Assert.Equal("magnet-ui-submitted: infohash=none mode=add-url-v2-only-refused", line);
        Assert.True(BitTorrentV2Detector.IsV2OnlyMagnet(V2OnlyMagnet));
        Assert.Contains("Not supported by the download engine", BitTorrentV2Detector.NotSupportedMessage,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NonMagnetAndGarbageProduceNull()
    {
        Assert.Null(MagnetSubmissionAudit.Describe("https://example.com/file.zip", MagnetSubmissionAudit.AddUrlMode));
        Assert.Null(MagnetSubmissionAudit.Describe("", MagnetSubmissionAudit.AddUrlMode));
        Assert.Null(MagnetSubmissionAudit.Describe(null, MagnetSubmissionAudit.AddUrlMode));
        // magnet: scheme but no btih/btmh - parse failure still audits, never silently.
        Assert.Equal("magnet-ui-submitted: infohash=unknown mode=add-url",
            MagnetSubmissionAudit.Describe("magnet:?dn=x", MagnetSubmissionAudit.AddUrlMode));
    }
}
