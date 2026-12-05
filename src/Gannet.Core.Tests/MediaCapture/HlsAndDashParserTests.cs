using Gannet.Core.MediaCapture;
using Xunit;

namespace Gannet.Core.Tests.MediaCapture;

public class HlsAndDashParserTests
{
    private static readonly Uri MasterUri = new("https://example.test/stream/master.m3u8");
    private static readonly Uri MpdUri = new("https://example.test/m.mpd");

    [Fact]
    public void HlsMaster_ThreeQualities_SortedDescending_WithAudioPairing()
    {
        var master = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",LANGUAGE="en",NAME="English",URI="audio.m3u8",DEFAULT=YES
            #EXT-X-STREAM-INF:BANDWIDTH=8000000,RESOLUTION=1920x1080,CODECS="avc1.640028",AUDIO="audio"
            1080p.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=3000000,RESOLUTION=1280x720,CODECS="avc1.4d401f",AUDIO="audio"
            720p.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=854x480,CODECS="avc1.4d401e",AUDIO="audio"
            480p.m3u8
            """;

        var parsed = new HlsManifestParser().Parse(master, MasterUri);
        Assert.True(parsed.IsSuccess, parsed.Reason);
        Assert.True(parsed.IsMaster);
        Assert.Equal(new[] { 1080, 720, 480 }, parsed.Qualities.Select(q => q.Height!.Value));
        Assert.Equal("https://example.test/stream/1080p.m3u8", parsed.Qualities[0].SourceUri.ToString());
        Assert.All(parsed.Qualities, q => Assert.Equal("English", q.Audio?.Language));
    }

    [Fact]
    public void HlsMedia_InitMapByteRangeAndLiveFlag()
    {
        var media = """
            #EXTM3U
            #EXT-X-TARGETDURATION:10
            #EXT-X-MAP:URI="init.mp4"
            #EXTINF:10.0,
            seg0.m4s
            #EXT-X-BYTERANGE:9000@100
            #EXTINF:10.0,
            seg1.m4s
            """;

        var parsed = new HlsManifestParser().Parse(media, MasterUri);
        Assert.True(parsed.IsSuccess, parsed.Reason);
        Assert.False(parsed.IsMaster);
        Assert.True(parsed.IsLiveStream);
        var segments = Assert.Single(parsed.Qualities).Video!.Segments;
        Assert.Equal(2, segments.Count);
        Assert.Equal("https://example.test/stream/init.mp4", segments[0].InitializationUri);
        Assert.Null(segments[0].ByteRangeLength);
        Assert.Equal(9000, segments[1].ByteRangeLength);
        Assert.Equal(100, segments[1].ByteRangeStart);
        Assert.Equal(TimeSpan.FromSeconds(10), segments[0].Duration);
    }

    [Fact]
    public void Dash_NestedBaseUrlsSegmentListAndTemplate_ResolveExactlyAndPairAudio()
    {
        var mpd = """
            <MPD mediaPresentationDuration="PT20S">
              <BaseURL>https://example.test/cdn/</BaseURL>
              <Period>
                <BaseURL>p1/</BaseURL>
                <AdaptationSet mimeType="video/mp4">
                  <BaseURL>v/</BaseURL>
                  <SegmentList>
                    <Initialization sourceURL="init.mp4"/>
                    <SegmentURL media="seg1.m4s"/>
                    <SegmentURL media="seg2.m4s"/>
                  </SegmentList>
                  <Representation id="v1" width="1920" height="1080" bandwidth="5000000"/>
                </AdaptationSet>
                <AdaptationSet mimeType="audio/mp4" lang="en">
                  <SegmentTemplate timescale="1000" duration="5000" startNumber="1"
                     initialization="a-init-$RepresentationID$.mp4" media="a-$Number%04d$-$Time$.m4s"/>
                  <Representation id="a1" bandwidth="128000"/>
                </AdaptationSet>
              </Period>
            </MPD>
            """;

        var parsed = new DashManifestParser().Parse(mpd, MpdUri);
        Assert.True(parsed.IsSuccess, parsed.Reason);
        Assert.Equal(2, parsed.Qualities.Count); // one video + Audio only
        var video = parsed.Qualities.Single(q => q.Video is not null);
        Assert.Equal(1080, video.Height);
        Assert.Equal("https://example.test/cdn/p1/v/init.mp4", video.Video!.InitializationUri);
        Assert.Equal(new[]
        {
            "https://example.test/cdn/p1/v/seg1.m4s",
            "https://example.test/cdn/p1/v/seg2.m4s"
        }, video.Video.Segments.Select(s => s.Uri.ToString()));

        var audio = video.Audio!;
        Assert.Equal(4, audio.Segments.Count);
        Assert.Equal("https://example.test/cdn/p1/a-init-a1.mp4", audio.InitializationUri);
        Assert.Equal("https://example.test/cdn/p1/a-0001-0.m4s", audio.Segments[0].Uri.ToString());
        Assert.Equal("https://example.test/cdn/p1/a-0002-5000.m4s", audio.Segments[1].Uri.ToString());
        Assert.Contains(parsed.Qualities, q => q.IsAudioOnly);
    }
}
