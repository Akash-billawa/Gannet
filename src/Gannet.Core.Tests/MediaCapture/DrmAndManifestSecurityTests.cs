using System.Diagnostics;
using System.Text;
using Gannet.Core.MediaCapture;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.MediaCapture;

public class DrmAndManifestSecurityTests
{
    private static readonly Uri Base = new("https://example.test/stream/master.m3u8");
    private static readonly DrmDetectionPolicy Drm = new();

    [Theory]
    [InlineData("METHOD=SAMPLE-AES", DrmSchemeKind.SampleAes)]
    [InlineData("METHOD=SAMPLE-AES-CENC", DrmSchemeKind.SampleAes)]
    [InlineData("METHOD=AES-128,KEYFORMAT=\"com.apple.streamingkeydelivery/1.0/keys\"", DrmSchemeKind.FairPlay)]
    [InlineData("METHOD=AES-128,KEYFORMAT=\"urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed\"", DrmSchemeKind.Widevine)]
    [InlineData("METHOD=AES-128,KEYFORMAT=\"com.microsoft.playready\"", DrmSchemeKind.PlayReady)]
    [InlineData("METHOD=AES-128,KEYFORMAT=\"urn:uuid:1077efec-c0b2-4d02-ace3-3c1e52e2fb4b\"", DrmSchemeKind.ClearKey)]
    public void HlsProtectedSchemes_AreRefusedWithPlainEnglishMessage(string key, DrmSchemeKind expected)
    {
        var playlist = $"#EXTM3U\n#EXT-X-KEY:{key},URI=\"https://keys.example.test/k\"\n#EXTINF:4,\nseg.ts\n";
        var result = Drm.InspectHls(playlist, Base);
        Assert.True(result.IsProtected);
        Assert.Equal(expected, result.Scheme);
        Assert.Equal("ERR_DRM_PROTECTED", result.ErrorCode);
        Assert.Contains("does not bypass DRM", result.UserMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("KEYFORMAT", result.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void HlsMethodNoneAndIdentityAes128_AreNotDrm()
    {
        var none = Drm.InspectHls("#EXTM3U\n#EXT-X-KEY:METHOD=NONE\n#EXTINF:4,\nseg.ts\n", Base);
        Assert.False(none.IsProtected);
        Assert.Equal(DrmSchemeKind.None, none.Scheme);

        var aes = Drm.InspectHls(
            "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,KEYFORMAT=\"identity\",URI=\"https://keys.example.test/k\"\n#EXTINF:4,\nseg.ts\n", Base);
        Assert.False(aes.IsProtected);
        Assert.True(aes.RequiresAes128Key);
        Assert.NotNull(aes.KeyUri);
    }

    [Theory]
    [InlineData("urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed", DrmSchemeKind.Widevine)]
    [InlineData("urn:uuid:9a04f079-9840-4286-ab92-e65be0885f95", DrmSchemeKind.PlayReady)]
    [InlineData("urn:uuid:94ce86fb-07ff-4f43-adb8-93d2fa968ca2", DrmSchemeKind.FairPlay)]
    [InlineData("urn:uuid:1077efec-c0b2-4d02-ace3-3c1e52e2fb4b", DrmSchemeKind.ClearKey)]
    [InlineData("urn:mpeg:dash:mp4protection:2011", DrmSchemeKind.UnknownDrm)]
    public void DashContentProtection_IsRefused(string schemeId, DrmSchemeKind expected)
    {
        var value = schemeId.Contains("mp4protection") ? "cenc" : "";
        var mpd = $"<MPD><Period><AdaptationSet><ContentProtection schemeIdUri=\"{schemeId}\" value=\"{value}\"/>" +
                  "<Representation id=\"v1\" width=\"1920\" height=\"1080\" bandwidth=\"4000000\"/></AdaptationSet></Period></MPD>";
        var result = Drm.InspectDash(mpd);
        Assert.True(result.IsProtected);
        Assert.Equal(expected, result.Scheme);
        Assert.Equal("ERR_DRM_PROTECTED", result.ErrorCode);
    }

    [Fact]
    public void DashXxeAndEntityBomb_AreRejectedWithoutFileAccess()
    {
        var xxe = "<!DOCTYPE mpd [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]>" +
                  "<MPD><Period><AdaptationSet><Representation id=\"v\" width=\"8\" height=\"8\">&xxe;</Representation>" +
                  "</AdaptationSet></Period></MPD>";
        var parsed = new DashManifestParser().Parse(xxe, new Uri("https://example.test/m.mpd"));
        Assert.False(parsed.IsSuccess);
        Assert.Equal("ERR_MANIFEST_INVALID", parsed.ErrorCode);

        var detector = Drm.InspectDash(xxe);
        Assert.True(detector.IsInvalid);
        Assert.Equal("ERR_MANIFEST_INVALID", detector.ErrorCode);
    }

    [Fact]
    public void DashSegmentTimelineRepeatBomb_IsRejectedFast()
    {
        var mpd = "<MPD mediaPresentationDuration=\"PT100H\"><Period><AdaptationSet mimeType=\"video/mp4\">" +
                  "<SegmentTemplate timescale=\"1000\" duration=\"100\" media=\"seg-$Number%04d$.m4s\" " +
                  "initialization=\"init-$RepresentationID$.mp4\"><SegmentTimeline>" +
                  "<S d=\"100\" r=\"999999999\"/></SegmentTimeline></SegmentTemplate>" +
                  "<Representation id=\"v\" width=\"1920\" height=\"1080\" bandwidth=\"4000000\"/>" +
                  "</AdaptationSet></Period></MPD>";
        var clock = Stopwatch.StartNew();
        var parsed = new DashManifestParser().Parse(mpd, new Uri("https://example.test/m.mpd"));
        clock.Stop();
        Assert.False(parsed.IsSuccess);
        Assert.Equal("ERR_MANIFEST_LIMIT_EXCEEDED", parsed.ErrorCode);
        Assert.True(clock.ElapsedMilliseconds < 50, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("http://example.test/seg1.ts", "ERR_HTTPS_DOWNGRADE_BLOCKED")]
    [InlineData("http://169.254.169.254/latest/meta-data", "ERR_HTTPS_DOWNGRADE_BLOCKED")]
    [InlineData("file:///C:/Windows/win.ini", "ERR_INVALID_URL")]
    public void HlsSegmentUris_AreSecurityValidated(string segment, string expected)
    {
        var playlist = $"#EXTM3U\n#EXTINF:4,\n{segment}\n";
        var parsed = new HlsManifestParser().Parse(playlist, Base);
        Assert.False(parsed.IsSuccess);
        Assert.Equal(expected, parsed.ErrorCode);
    }

    [Fact]
    public void ManifestSizeCap_IsEnforcedWithoutUnboundedBuffering()
    {
        var huge = "#EXTM3U\n" + new string('x', ResourceLimitsPolicy.Default.MaxManifestBytes);
        var parsed = new HlsManifestParser().Parse(huge, Base);
        Assert.False(parsed.IsSuccess);
        Assert.Equal("ERR_MANIFEST_LIMIT_EXCEEDED", parsed.ErrorCode);
    }
}
