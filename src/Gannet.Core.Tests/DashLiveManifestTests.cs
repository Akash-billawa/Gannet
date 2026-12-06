using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// Dynamic MPD parsing is enabled ONLY through allowDynamic, which the DVR live
// recorder passes. The default download path must keep rejecting it.
public class DashLiveManifestTests
{
    private const string DynamicTimeline = """
        <?xml version="1.0"?>
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="dynamic"
             availabilityStartTime="2026-11-30T10:00:00Z"
             minimumUpdatePeriod="PT2S" timeShiftBufferDepth="PT20S">
          <Period>
            <AdaptationSet contentType="video" mimeType="video/mp4" lang="en">
              <Representation id="v1" bandwidth="1000000" width="1280" height="720" codecs="avc1.4d401f">
                <SegmentTemplate timescale="1" duration="2" startNumber="1"
                  initialization="init.mp4" media="seg-$Number$.m4s">
                  <SegmentTimeline>
                    <S t="0" d="2" r="2"/>
                  </SegmentTimeline>
                </SegmentTemplate>
              </Representation>
            </AdaptationSet>
          </Period>
        </MPD>
        """;

    [Fact]
    public void DynamicRejectedByDefault()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DashManifestParser.Parse(DynamicTimeline, new Uri("https://cdn.test/live.mpd")));
        Assert.Contains("dynamic DASH manifests are not supported", error.Message);
    }

    [Fact]
    public void DynamicAcceptedForRecordingWithStableIdentity()
    {
        var manifest = DashManifestParser.Parse(
            DynamicTimeline, new Uri("https://cdn.test/live.mpd"), allowDynamic: true);
        Assert.True(manifest.IsDynamic);
        var video = Assert.Single(manifest.Videos);
        Assert.Equal(3, video.Segments.Count);
        Assert.Equal(new long?[] { 1, 2, 3 }, video.Segments.Select(s => s.Number));
        Assert.Equal(new long?[] { 0, 2, 4 }, video.Segments.Select(s => s.Time));
        Assert.Equal("https://cdn.test/seg-1.m4s", video.Segments[0].Uri.AbsoluteUri);
        Assert.Equal("https://cdn.test/init.mp4", video.InitializationUri!.AbsoluteUri);
    }

    [Fact]
    public void OpenEndedRepeatRefusedForLive()
    {
        var text = DynamicTimeline.Replace("r=\"2\"", "r=\"-1\"");
        var error = Assert.Throws<InvalidOperationException>(() =>
            DashManifestParser.Parse(text, new Uri("https://cdn.test/live.mpd"), allowDynamic: true));
        Assert.Contains("open-ended repeat", error.Message);
    }

    [Fact]
    public void DynamicTemplateWithoutTimelineRefused()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="dynamic" minimumUpdatePeriod="PT2S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v1" bandwidth="1000000" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="init.mp4" media="seg-$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var error = Assert.Throws<InvalidOperationException>(() =>
            DashManifestParser.Parse(text, new Uri("https://cdn.test/live.mpd"), allowDynamic: true));
        Assert.Contains("without SegmentTimeline", error.Message);
    }

    [Fact]
    public void DynamicSegmentListUsesUrlIdentity()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="dynamic" minimumUpdatePeriod="PT2S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v1" bandwidth="1000000" codecs="avc1.4d401f">
                    <SegmentList>
                      <Initialization sourceURL="init.mp4"/>
                      <SegmentURL media="a.m4s"/>
                      <SegmentURL media="b.m4s"/>
                    </SegmentList>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(
            text, new Uri("https://cdn.test/live.mpd"), allowDynamic: true);
        var video = Assert.Single(manifest.Videos);
        Assert.Equal(2, video.Segments.Count);
        Assert.All(video.Segments, s => Assert.Null(s.Number));
        Assert.Equal("https://cdn.test/b.m4s", video.Segments[1].Uri.AbsoluteUri);
    }

    [Fact]
    public void StaticHasNoLiveDynamicFlag()
    {
        var text = DynamicTimeline.Replace("type=\"dynamic\"", "type=\"static\"")
            .Replace("minimumUpdatePeriod=\"PT2S\" timeShiftBufferDepth=\"PT20S\"", "");
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/vod.mpd"));
        Assert.False(manifest.IsDynamic);
    }
}
