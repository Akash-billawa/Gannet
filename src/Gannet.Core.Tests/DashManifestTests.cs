using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class DashManifestTests
{
    [Fact]
    public void SegmentTemplate_Builds_Init_And_Numbered_Segments()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <BaseURL>./</BaseURL>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="$RepresentationID$/init.mp4"
                      media="$RepresentationID$/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal("v720", video.Id);
        Assert.Equal(2400000, video.Bandwidth);
        Assert.Equal("720p", video.Quality);
        Assert.Equal("https://cdn.test/v720/init.mp4", video.InitializationUri!.AbsoluteUri);
        Assert.Equal(3, video.Segments.Count);
        Assert.Equal("https://cdn.test/v720/1.m4s", video.Segments[0].Uri.AbsoluteUri);
        Assert.Equal("https://cdn.test/v720/2.m4s", video.Segments[1].Uri.AbsoluteUri);
        Assert.Equal("https://cdn.test/v720/3.m4s", video.Segments[2].Uri.AbsoluteUri);
    }

    [Fact]
    public void Relative_Segments_Inherit_Signed_Manifest_Query()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="video/avc1/8" bandwidth="4408552" width="1920" height="1080" codecs="avc1.640028">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="$RepresentationID$/init.mp4"
                      media="$RepresentationID$/seg-$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var token = "exp=1792753430~acl=/media/show~hmac=abc";
        var manifest = DashManifestParser.Parse(
            text, new Uri($"https://cdn.test/media/show/master.mpd?hdnea={token}"));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal(
            $"https://cdn.test/media/show/video/avc1/8/init.mp4?hdnea={token}",
            video.InitializationUri!.AbsoluteUri);
        Assert.Equal(
            $"https://cdn.test/media/show/video/avc1/8/seg-1.m4s?hdnea={token}",
            video.Segments[0].Uri.AbsoluteUri);
    }

    [Fact]
    public void Relative_Segments_Strip_Single_Resource_CloudFront_Signatures_From_Manifest_Query()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT2S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="video/avc1/8" bandwidth="1000000" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="$RepresentationID$/init.mp4"
                      media="$RepresentationID$/seg-$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifestUrl = "https://cdn.test/media/show/master.mpd?ttl=86400&hdnea=exp=123~acl=/media/show&Expires=123&Signature=abc&Key-Pair-Id=K123";
        var manifest = DashManifestParser.Parse(text, new Uri(manifestUrl));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal(
            "https://cdn.test/media/show/video/avc1/8/init.mp4?ttl=86400&hdnea=exp=123~acl=/media/show",
            video.InitializationUri!.AbsoluteUri);
        Assert.Equal(
            "https://cdn.test/media/show/video/avc1/8/seg-1.m4s?ttl=86400&hdnea=exp=123~acl=/media/show",
            video.Segments[0].Uri.AbsoluteUri);
    }

    [Fact]
    public void Relative_Segment_Query_Overrides_Manifest_Query()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT2S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v" bandwidth="1000000" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.mp4?x=1" media="seg-$Number$.m4s?x=1"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(
            text, new Uri("https://cdn.test/manifest.mpd?hdnea=secret"));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal("https://cdn.test/init.mp4?x=1", video.InitializationUri!.AbsoluteUri);
        Assert.Equal("https://cdn.test/seg-1.m4s?x=1", video.Segments[0].Uri.AbsoluteUri);
    }

    [Fact]
    public void Audio_Quality_Uses_Idm_Binary_Kbps()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT2S">
              <Period>
                <AdaptationSet contentType="audio" mimeType="audio/mp4">
                  <Representation id="a" bandwidth="4408552" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.m4a" media="seg-$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v" bandwidth="1000000" width="640" height="360" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.mp4" media="seg-$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        Assert.Equal("4305 kbps", Assert.Single(manifest.Audios).Quality);
    }

    [Fact]
    public void Main_Role_Audio_Is_Preferred_Over_Higher_Bandwidth()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT2S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v" bandwidth="1000000" width="640" height="360" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.mp4" media="seg-$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="audio" mimeType="audio/mp4" lang="hi">
                  <Role schemeIdUri="urn:mpeg:dash:role:2011" value="main"/>
                  <Representation id="audio/hi" bandwidth="129626" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.m4a" media="seg-$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="audio" mimeType="audio/mp4" lang="te">
                  <Representation id="audio/te" bandwidth="129665" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="init.m4a" media="seg-$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        Assert.Equal("audio/hi", manifest.Audios[0].Id);
        Assert.True(manifest.Audios[0].IsMain);
        Assert.Equal("audio/te", manifest.Audios[1].Id);
    }

    [Fact]
    public void SegmentTimeline_Builds_Time_Templated_Segments()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT20S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v" bandwidth="1000000" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" media="$RepresentationID$/$Time$.m4s"
                      initialization="$RepresentationID$/init.mp4">
                      <SegmentTimeline>
                        <S t="0" d="5" r="1"/>
                        <S t="10" d="10"/>
                      </SegmentTimeline>
                    </SegmentTemplate>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal(3, video.Segments.Count);
        Assert.Equal("https://cdn.test/v/0.m4s", video.Segments[0].Uri.AbsoluteUri);
        Assert.Equal("https://cdn.test/v/5.m4s", video.Segments[1].Uri.AbsoluteUri);
        Assert.Equal("https://cdn.test/v/10.m4s", video.Segments[2].Uri.AbsoluteUri);
    }

    [Fact]
    public void SegmentList_Builds_Init_And_Ranges()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT10S">
              <Period>
                <BaseURL>./</BaseURL>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v" bandwidth="1000000" codecs="avc1.42c01e">
                    <SegmentList>
                      <Initialization sourceURL="init.mp4"/>
                      <SegmentURL media="seg1.m4s" mediaRange="0-99"/>
                      <SegmentURL media="seg2.m4s" mediaRange="100-199"/>
                    </SegmentList>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        var video = Assert.Single(manifest.Videos);
        Assert.Equal("https://cdn.test/init.mp4", video.InitializationUri!.AbsoluteUri);
        Assert.Equal(2, video.Segments.Count);
        Assert.Equal(0, video.Segments[0].RangeStart);
        Assert.Equal(100, video.Segments[0].RangeLength);
        Assert.Equal(100, video.Segments[1].RangeStart);
        Assert.Equal(100, video.Segments[1].RangeLength);
    }

    [Fact]
    public void ContentProtection_Marks_Representation()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="clear" bandwidth="1000000" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="clear/init.mp4" media="clear/$Number$.m4s"/>
                  </Representation>
                  <Representation id="drm" bandwidth="2000000" codecs="avc1.42c01e">
                    <ContentProtection schemeIdUri="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed"/>
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="drm/init.mp4" media="drm/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        Assert.Equal(2, manifest.Videos.Count);
        Assert.False(manifest.Videos.Single(v => v.Id == "clear").IsProtected);
        Assert.True(manifest.Videos.Single(v => v.Id == "drm").IsProtected);
    }

    [Fact]
    public void Text_AdaptationSets_Are_Parsed_As_Subtitle_Tracks()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT10S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="v/init.mp4" media="v/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="text" mimeType="text/vtt" lang="en">
                  <Role schemeIdUri="urn:mpeg:dash:role:2011" value="subtitle"/>
                  <Representation id="subtitle/lang_eng/subtitle">
                    <BaseURL>subtitle/lang_eng/subtitle.vtt</BaseURL>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="text" mimeType="text/vtt" lang="es">
                  <Role schemeIdUri="urn:mpeg:dash:role:2011" value="subtitle"/>
                  <Label>Español</Label>
                  <Representation id="subtitle/lang_spa/subtitle" bandwidth="12000">
                    <BaseURL>subtitle/lang_spa/subtitle.vtt</BaseURL>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/show/manifest.mpd"));
        Assert.Single(manifest.Videos);
        Assert.Empty(manifest.Audios);
        Assert.Equal(2, manifest.Texts.Count);
        var english = manifest.Texts.Single(t => t.Id == "subtitle/lang_eng/subtitle");
        Assert.Equal("en", english.Language);
        Assert.Equal("text/vtt", english.MimeType);
        Assert.Equal(0, english.Bandwidth);
        Assert.False(english.IsProtected);
        Assert.Equal("https://cdn.test/show/subtitle/lang_eng/subtitle.vtt",
            Assert.Single(english.Segments).Uri.AbsoluteUri);
        var spanish = manifest.Texts.Single(t => t.Id == "subtitle/lang_spa/subtitle");
        Assert.Equal("es", spanish.Language);
        Assert.Equal("Español", spanish.Label);
    }

    [Fact]
    public void Text_Only_Manifest_Is_Accepted()
    {
        var text = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT10S">
              <Period>
                <AdaptationSet contentType="text" mimeType="text/vtt" lang="en">
                  <Representation id="sub-en">
                    <BaseURL>sub-en.vtt</BaseURL>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        var manifest = DashManifestParser.Parse(text, new Uri("https://cdn.test/manifest.mpd"));
        Assert.Empty(manifest.Videos);
        Assert.Equal("sub-en", Assert.Single(manifest.Texts).Id);
    }

    [Fact]
    public async Task PrepareDash_And_Run_Writes_Sidecar_Vtt()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT4S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="v/init.mp4" media="v/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="text" mimeType="text/vtt" lang="en">
                  <Representation id="subtitle/lang_eng/subtitle">
                    <BaseURL>subtitle/lang_eng/subtitle.vtt</BaseURL>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        const string vtt = "WEBVTT\n\n00:00:00.000 --> 00:00:02.000\nHello from DASH\n";
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/show/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/show/subtitle/lang_eng/subtitle.vtt"] = Encoding.UTF8.GetBytes(vtt)
        });
        using var client = new HttpClient();
        var plan = await TextTrackDownloader.PrepareDashAsync(client,
            server.Uri("/show/manifest.mpd"), "subtitle/lang_eng/subtitle");
        Assert.Equal(".vtt", plan.Extension);
        Assert.Equal("text", plan.Container);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-sub-{Guid.NewGuid():N}.vtt");
        try
        {
            var written = await new TextTrackDownloader(client).RunAsync(plan, target);
            Assert.True(written > 0);
            Assert.Equal(vtt, await File.ReadAllTextAsync(target));
            Assert.Equal(1, server.Hits("/show/subtitle/lang_eng/subtitle.vtt"));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Merges_Hls_Subtitle_Segments_Into_One_Vtt()
    {
        const string playlist = """
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-TARGETDURATION:2
            #EXT-X-MEDIA-SEQUENCE:0
            #EXTINF:2.0,
            seg0.vtt
            #EXTINF:2.0,
            seg1.vtt
            #EXT-X-ENDLIST
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/subs/en/index.m3u8"] = Encoding.UTF8.GetBytes(playlist),
            ["/subs/en/seg0.vtt"] = Encoding.UTF8.GetBytes(
                "WEBVTT\n\n00:00:00.000 --> 00:00:02.000\nFirst cue\n"),
            ["/subs/en/seg1.vtt"] = Encoding.UTF8.GetBytes(
                "WEBVTT\n\n00:00:02.000 --> 00:00:04.000\nSecond cue\n")
        });
        using var client = new HttpClient();
        var plan = await TextTrackDownloader.PrepareHlsAsync(client, server.Uri("/subs/en/index.m3u8"));
        Assert.Equal(".vtt", plan.Extension);
        Assert.Equal(2, plan.Parts.Count);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-sub-{Guid.NewGuid():N}.vtt");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Single(Regex.Matches(output, "WEBVTT"));
            Assert.Contains("First cue", output);
            Assert.Contains("Second cue", output);
            Assert.StartsWith("WEBVTT\n\n00:00:00.000 --> 00:00:02.000", output);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Decrypts_Aes_128_Hls_Subtitle_Segments()
    {
        const string playlist = """
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-TARGETDURATION:2
            #EXT-X-MEDIA-SEQUENCE:7
            #EXT-X-KEY:METHOD=AES-128,URI="key.bin"
            #EXTINF:2.0,
            seg0.vtt
            #EXTINF:2.0,
            seg1.vtt
            #EXT-X-ENDLIST
            """;
        var key = new byte[]
        {
            0x10, 0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87,
            0x98, 0xA9, 0xBA, 0xCB, 0xDC, 0xED, 0xFE, 0x0F
        };
        var first = Encoding.UTF8.GetBytes("WEBVTT\n\n00:00:00.000 --> 00:00:02.000\nKey one\n");
        var second = Encoding.UTF8.GetBytes("WEBVTT\n\n00:00:02.000 --> 00:00:04.000\nKey two\n");
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/subs/enc/index.m3u8"] = Encoding.UTF8.GetBytes(playlist),
            ["/subs/enc/key.bin"] = key,
            ["/subs/enc/seg0.vtt"] = EncryptSegment(first, key, 7),
            ["/subs/enc/seg1.vtt"] = EncryptSegment(second, key, 8)
        });
        using var client = new HttpClient();
        var plan = await TextTrackDownloader.PrepareHlsAsync(client, server.Uri("/subs/enc/index.m3u8"));
        Assert.All(plan.Parts, part => Assert.NotNull(part.Key));

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-enc-{Guid.NewGuid():N}.vtt");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Contains("Key one", output);
            Assert.Contains("Key two", output);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Merges_Ttml_Segment_Documents()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT4S">
              <Period>
                <AdaptationSet contentType="text" mimeType="application/ttml+xml" lang="en">
                  <Representation id="sub-ttml" bandwidth="4000">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      media="subs/$Number$.ttml"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        const string first = """
            <?xml version="1.0" encoding="utf-8"?>
            <tt xmlns="http://www.w3.org/ns/ttml"><body><div><p begin="0s" end="2s">First TTML</p></div></body></tt>
            """;
        const string second = """
            <?xml version="1.0" encoding="utf-8"?>
            <tt xmlns="http://www.w3.org/ns/ttml"><body><div><p begin="2s" end="4s">Second TTML</p></div></body></tt>
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/subs/1.ttml"] = Encoding.UTF8.GetBytes(first),
            ["/subs/2.ttml"] = Encoding.UTF8.GetBytes(second)
        });
        using var client = new HttpClient();
        var plan = await TextTrackDownloader.PrepareDashAsync(client, server.Uri("/manifest.mpd"), "sub-ttml");
        Assert.Equal(".ttml", plan.Extension);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-ttml-{Guid.NewGuid():N}.ttml");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Contains("First TTML", output);
            Assert.Contains("Second TTML", output);
            Assert.Single(Regex.Matches(output, "<body"));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Extracts_Wvtt_Samples_From_Fragmented_Mp4()
    {
        var sample = Mp4Box("vttc", Mp4Box("payl", Encoding.UTF8.GetBytes("Hello from wvtt")));
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/text/init.mp4"] = Mp4TextInit(timescale: 1000),
            ["/text/1.m4s"] = Mp4TextSegment(sample, duration: 2000)
        });
        using var client = new HttpClient();
        var plan = new TextTrackPlan(server.Uri("/text/init.mp4"), "wvtt", ".vtt", "mp4",
        [
            new TextTrackPart(server.Uri("/text/init.mp4")),
            new TextTrackPart(server.Uri("/text/1.m4s"))
        ]);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-wvtt-{Guid.NewGuid():N}.vtt");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Contains("WEBVTT", output);
            Assert.Contains("00:00:00.000 --> 00:00:02.000", output);
            Assert.Contains("Hello from wvtt", output);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Extracts_Stpp_Ttml_Samples_From_Fragmented_Mp4()
    {
        const string ttml =
            """<?xml version="1.0" encoding="utf-8"?><tt xmlns="http://www.w3.org/ns/ttml"><body><div><p begin="0s" end="2s">Hello from stpp</p></div></body></tt>""";
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/text/init.mp4"] = Mp4TextInit(timescale: 1000),
            ["/text/1.m4s"] = Mp4TextSegment(Encoding.UTF8.GetBytes(ttml), duration: 2000)
        });
        using var client = new HttpClient();
        var plan = new TextTrackPlan(server.Uri("/text/init.mp4"), "stpp", ".ttml", "mp4",
        [
            new TextTrackPart(server.Uri("/text/init.mp4")),
            new TextTrackPart(server.Uri("/text/1.m4s"))
        ]);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-stpp-{Guid.NewGuid():N}.ttml");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Contains("<tt", output);
            Assert.Contains("Hello from stpp", output);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Run_Uses_Tfhd_Defaults_And_Moof_Base_Offset()
    {
        var sample = Mp4Box("vttc", Mp4Box("payl", Encoding.UTF8.GetBytes("Cue from tfhd defaults")));
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/text/init.mp4"] = Mp4TextInit(timescale: 1000),
            ["/text/1.m4s"] = Mp4TextSegment(sample, duration: 2000, tfhdDefaults: true)
        });
        using var client = new HttpClient();
        var plan = new TextTrackPlan(server.Uri("/text/init.mp4"), "wvtt", ".vtt", "mp4",
        [
            new TextTrackPart(server.Uri("/text/init.mp4")),
            new TextTrackPart(server.Uri("/text/1.m4s"))
        ]);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-tfhd-{Guid.NewGuid():N}.vtt");
        try
        {
            await new TextTrackDownloader(client).RunAsync(plan, target);
            var output = await File.ReadAllTextAsync(target);
            Assert.Contains("00:00:00.000 --> 00:00:02.000", output);
            Assert.Contains("Cue from tfhd defaults", output);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    // Minimal fragmented-MP4 text fixtures: moov/mdhd supplies the timescale,
    // and each media segment is one moof/traf/trun sample followed by mdat.
    private static byte[] Mp4TextInit(uint timescale)
    {
        var mdhd = Mp4FullBox("mdhd", 0, 0,
            Mp4U32(0), Mp4U32(0), Mp4U32(timescale), Mp4U32(0), new byte[] { 0x55, 0xC4, 0, 0 });
        return Mp4Box("moov", Mp4Box("trak", Mp4Box("mdia", mdhd)));
    }

    private static byte[] Mp4TextSegment(byte[] sample, uint duration, bool tfhdDefaults = false)
    {
        var mdat = Mp4Box("mdat", sample);
        var tfhd = tfhdDefaults
            ? Mp4FullBox("tfhd", 0, 0x020000u | 0x8u | 0x10u,
                Mp4U32(1), Mp4U32(duration), Mp4U32((uint)sample.Length))
            : Mp4FullBox("tfhd", 0, 0, Mp4U32(1));
        var tfdt = Mp4FullBox("tfdt", 0, 0, Mp4U32(0));
        var moof = BuildMoof(0);
        var dataOffset = moof.Length + 8; // skip the mdat size/type header
        moof = BuildMoof(dataOffset);
        return [.. moof, .. mdat];

        byte[] BuildMoof(long offset)
        {
            var trun = tfhdDefaults
                ? Mp4FullBox("trun", 0, 0x1, Mp4U32(1), Mp4I32(offset))
                : Mp4FullBox("trun", 0, 0x1 | 0x100 | 0x200,
                    Mp4U32(1), Mp4I32(offset), Mp4U32(duration), Mp4U32((uint)sample.Length));
            return Mp4Box("moof", Mp4Box("traf", tfhd, tfdt, trun));
        }
    }

    private static byte[] Mp4Box(string type, params byte[][] children)
    {
        var length = 8 + children.Sum(c => c.Length);
        var box = new byte[length];
        box[0] = (byte)(length >> 24);
        box[1] = (byte)(length >> 16);
        box[2] = (byte)(length >> 8);
        box[3] = (byte)length;
        Encoding.ASCII.GetBytes(type, 0, 4, box, 4);
        var at = 8;
        foreach (var child in children)
        {
            Buffer.BlockCopy(child, 0, box, at, child.Length);
            at += child.Length;
        }
        return box;
    }

    private static byte[] Mp4FullBox(string type, byte version, uint flags, params byte[][] fields)
    {
        var header = new byte[4];
        header[0] = version;
        header[1] = (byte)(flags >> 16);
        header[2] = (byte)(flags >> 8);
        header[3] = (byte)flags;
        return Mp4Box(type, [header, .. fields]);
    }

    private static byte[] Mp4U32(uint value)
        => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static byte[] Mp4I32(long value)
        => Mp4U32((uint)value);

    private static byte[] EncryptSegment(byte[] payload, byte[] key, long sequence)
    {
        var iv = new byte[16];
        var seq = BitConverter.GetBytes(sequence);
        if (BitConverter.IsLittleEndian) Array.Reverse(seq);
        Array.Copy(seq, 0, iv, 8, 8);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = System.Security.Cryptography.CipherMode.CBC;
        aes.Padding = System.Security.Cryptography.PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(payload, 0, payload.Length);
    }

    [Fact]
    public async Task Prepare_Selects_Requested_Representations_And_Sizes()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <BaseURL>./</BaseURL>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v360" bandwidth="800000" width="640" height="360" codecs="avc1.42c01e">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="v360/init.mp4" media="v360/$Number$.m4s"/>
                  </Representation>
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="v720/init.mp4" media="v720/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="audio" mimeType="audio/mp4">
                  <Representation id="a128" bandwidth="128000" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="a128/init.m4a" media="a128/$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/v720/init.mp4"] = new byte[100],
            ["/v720/1.m4s"] = new byte[10],
            ["/v720/2.m4s"] = new byte[20],
            ["/v720/3.m4s"] = new byte[30],
            ["/a128/init.m4a"] = new byte[50],
            ["/a128/1.m4a"] = new byte[5],
            ["/a128/2.m4a"] = new byte[5],
            ["/a128/3.m4a"] = new byte[5]
        });
        using var client = new HttpClient();
        var plan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"), "v720", "a128");
        Assert.Equal("v720", plan.Video!.Id);
        Assert.Equal("720p", plan.Quality);
        Assert.Equal("a128", plan.Audio!.Id);
        Assert.Equal(225, plan.TotalBytes);
    }

    [Fact]
    public async Task Prepare_Rejects_All_Drm_Videos()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="drm" bandwidth="2400000" codecs="avc1.4d401f">
                    <ContentProtection schemeIdUri="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed"/>
                    <SegmentTemplate timescale="1" duration="2"
                      initialization="drm/init.mp4" media="drm/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd)
        });
        using var client = new HttpClient();
        await Assert.ThrowsAsync<DashDrmException>(() =>
            DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd")));
    }

    [Fact]
    public async Task Run_Downloads_Streams_And_Muxes_Mp4()
    {
        var assetDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Dash");
        var mpd = FragmentedMpd();
        var routes = new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/video-init.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-init.m4v")),
            ["/video-1.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-1.m4v")),
            ["/video-2.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-2.m4v")),
            ["/audio-init.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-init.m4a")),
            ["/audio-1.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-1.m4a")),
            ["/audio-2.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-2.m4a"))
        };
        using var server = new RouteServer(routes);
        using var client = new HttpClient();
        var plan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"));
        Assert.Equal(280587, plan.TotalBytes);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-dash-{Guid.NewGuid():N}.mp4");
        try
        {
            var downloader = new DashDownloader(client, connections: 2);
            var written = await downloader.RunAsync(plan, target, null);
            Assert.True(File.Exists(target));
            Assert.True(written > 200000);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Interrupted_Run_Resumes_From_Completed_Dash_Parts()
    {
        var assetDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Dash");
        var routes = new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(FragmentedMpd()),
            ["/video-init.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-init.m4v")),
            ["/video-1.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-1.m4v")),
            ["/video-2.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-2.m4v")),
            ["/audio-init.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-init.m4a")),
            ["/audio-1.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-1.m4a")),
            ["/audio-2.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-2.m4a"))
        };
        using var server = new RouteServer(routes);
        foreach (var path in routes.Keys.Where(path => path != "/manifest.mpd"))
        {
            server.SetDelay(path, TimeSpan.FromMilliseconds(500));
        }

        using var client = new HttpClient();
        var plan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"));
        var target = Path.Combine(Path.GetTempPath(), $"gannet-dash-resume-{Guid.NewGuid():N}.mp4");
        var work = Path.Combine(Path.GetTempPath(), $"gannet-dash-resume-work-{Guid.NewGuid():N}");
        try
        {
            using (var cts = new CancellationTokenSource())
            {
                var run = new DashDownloader(client, connections: 1)
                    .RunAsync(plan, target, null, work, cts.Token);
                await WaitUntilAsync(
                    () => Directory.Exists(work) &&
                          (Directory.EnumerateFiles(work, "*.init", SearchOption.AllDirectories).Any() ||
                           Directory.EnumerateFiles(work, "*.seg", SearchOption.AllDirectories).Any()),
                    "no DASH part completed before cancel");
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            }

            Assert.False(File.Exists(target));
            var partRoutes = new (string Part, string Route)[]
            {
                (Path.Combine(work, "v-parts", "000000.init"), "/video-init.m4v"),
                (Path.Combine(work, "v-parts", "000001.seg"), "/video-1.m4v"),
                (Path.Combine(work, "v-parts", "000002.seg"), "/video-2.m4v"),
                (Path.Combine(work, "a-parts", "000000.init"), "/audio-init.m4a"),
                (Path.Combine(work, "a-parts", "000001.seg"), "/audio-1.m4a"),
                (Path.Combine(work, "a-parts", "000002.seg"), "/audio-2.m4a")
            };
            var completed = partRoutes.Where(part => File.Exists(part.Part)).ToList();
            Assert.NotEmpty(completed);
            Assert.True(completed.Count < partRoutes.Length);
            var hitsAfterCancel = completed.ToDictionary(
                part => part.Route, part => server.Hits(part.Route), StringComparer.OrdinalIgnoreCase);

            foreach (var path in routes.Keys.Where(path => path != "/manifest.mpd"))
            {
                server.SetDelay(path, TimeSpan.Zero);
            }
            // Re-prepare like an app restart would; the identical plan must
            // keep the saved parts instead of invalidating them.
            var resumedPlan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"));
            var written = await new DashDownloader(client, connections: 1)
                .RunAsync(resumedPlan, target, null, work);

            Assert.True(written > 200000);
            Assert.True(File.Exists(target));
            foreach (var pair in hitsAfterCancel)
            {
                Assert.Equal(pair.Value, server.Hits(pair.Key));
            }
            foreach (var part in partRoutes)
            {
                Assert.True(server.Hits(part.Route) >= 1);
            }
            Assert.False(Directory.Exists(work));
        }
        finally
        {
            try { File.Delete(target); } catch { }
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, message);
            await Task.Delay(20);
        }
    }

    private static string FragmentedMpd() => """
        <?xml version="1.0"?>
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT8S">
          <Period>
            <BaseURL>./</BaseURL>
            <AdaptationSet contentType="video" mimeType="video/mp4">
              <Representation id="video" bandwidth="254320" width="320" height="180" codecs="avc1.64000d">
                <SegmentTemplate timescale="30" duration="120" startNumber="1"
                  initialization="video-init.m4v" media="video-$Number$.m4v"/>
              </Representation>
            </AdaptationSet>
            <AdaptationSet contentType="audio" mimeType="audio/mp4">
              <Representation id="audio" bandwidth="67071" codecs="mp4a.40.5">
                <SegmentTemplate timescale="48000" duration="192512" startNumber="1"
                  initialization="audio-init.m4a" media="audio-$Number$.m4a"/>
              </Representation>
            </AdaptationSet>
          </Period>
        </MPD>
        """;

    [Fact]
    public async Task DashDownloader_Falls_Back_To_Clean_Url_On_503_With_Query()
    {
        var assetDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Dash");
        var routes = new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(FragmentedMpd()),
            ["/video-init.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-init.m4v")),
            ["/video-1.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-1.m4v")),
            ["/video-2.m4v"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "video-2.m4v")),
            ["/audio-init.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-init.m4a")),
            ["/audio-1.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-1.m4a")),
            ["/audio-2.m4a"] = await File.ReadAllBytesAsync(Path.Combine(assetDirectory, "audio-2.m4a"))
        };
        using var server = new RouteServer(routes);
        // Fail segment requests with 503 if they have query parameters, but succeed if clean
        server.StatusOverride = req =>
        {
            if (!string.IsNullOrEmpty(req.Url?.Query) && req.Url.AbsolutePath.EndsWith(".m4v"))
            {
                return 503;
            }
            return null;
        };

        using var client = new HttpClient();
        var manifestUriWithQuery = new Uri(server.Uri("/manifest.mpd").AbsoluteUri + "?hdnea=token123");
        var plan = await DashDownloader.PrepareAsync(client, manifestUriWithQuery);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-dash-503-{Guid.NewGuid():N}.mp4");
        try
        {
            var downloader = new DashDownloader(client, connections: 2);
            var written = await downloader.RunAsync(plan, target, null);
            Assert.True(File.Exists(target));
            Assert.True(written > 200000);
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public void DashMuxer_Muxes_Fragmented_Audio_And_Video()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"gannet-mux-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        var vPath = Path.Combine(temp, "video.mp4");
        var aPath = Path.Combine(temp, "audio.m4a");
        var outPath = Path.Combine(temp, "out.mp4");
        try
        {
            using (var fs = File.Create(vPath))
            {
                fs.Write(File.ReadAllBytes("Assets/Dash/video-init.m4v"));
                fs.Write(File.ReadAllBytes("Assets/Dash/video-1.m4v"));
                fs.Write(File.ReadAllBytes("Assets/Dash/video-2.m4v"));
            }
            using (var fs = File.Create(aPath))
            {
                fs.Write(File.ReadAllBytes("Assets/Dash/audio-init.m4a"));
                fs.Write(File.ReadAllBytes("Assets/Dash/audio-1.m4a"));
                fs.Write(File.ReadAllBytes("Assets/Dash/audio-2.m4a"));
            }
            DashMuxer.Mux(vPath, aPath, outPath);
            Assert.True(File.Exists(outPath));
            Assert.True(new FileInfo(outPath).Length > 200000);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    [Fact]
    public async Task DashDownloader_AudioOnly_Plan_Selects_Audio_And_Sets_IsAudioOnly()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="v720/init.mp4" media="v720/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="audio" mimeType="audio/mp4">
                  <Representation id="a128" bandwidth="128000" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="a128/init.m4a" media="a128/$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/v720/init.mp4"] = new byte[100],
            ["/v720/1.m4s"] = new byte[10],
            ["/a128/init.m4a"] = new byte[50],
            ["/a128/1.m4a"] = new byte[5],
            ["/a128/2.m4a"] = new byte[5],
            ["/a128/3.m4a"] = new byte[5]
        });
        using var client = new HttpClient();
        var plan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"), audioOnly: true);
        Assert.True(plan.IsAudioOnly);
        Assert.Null(plan.Video);
        Assert.NotNull(plan.Audio);
        Assert.Equal("a128", plan.Audio.Id);
        Assert.Equal(65, plan.TotalBytes);
    }

    [Fact]
    public async Task DashDownloader_AudioOnly_Downloads_Audio_Parts_Directly_Without_Video()
    {
        var mpd = """
            <?xml version="1.0"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT6S">
              <Period>
                <AdaptationSet contentType="video" mimeType="video/mp4">
                  <Representation id="v720" bandwidth="2400000" width="1280" height="720" codecs="avc1.4d401f">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="v720/init.mp4" media="v720/$Number$.m4s"/>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet contentType="audio" mimeType="audio/mp4">
                  <Representation id="a128" bandwidth="128000" codecs="mp4a.40.2">
                    <SegmentTemplate timescale="1" duration="2" startNumber="1"
                      initialization="a128/init.m4a" media="a128/$Number$.m4a"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/manifest.mpd"] = Encoding.UTF8.GetBytes(mpd),
            ["/v720/init.mp4"] = new byte[100],
            ["/v720/1.m4s"] = new byte[10],
            ["/a128/init.m4a"] = new byte[50],
            ["/a128/1.m4a"] = new byte[5],
            ["/a128/2.m4a"] = new byte[5],
            ["/a128/3.m4a"] = new byte[5]
        });
        using var client = new HttpClient();
        var plan = await DashDownloader.PrepareAsync(client, server.Uri("/manifest.mpd"), audioOnly: true);

        var tempDir = Path.Combine(Path.GetTempPath(), "dash-audio-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var targetFile = Path.Combine(tempDir, "podcast.m4a");
        try
        {
            var downloader = new DashDownloader(client, connections: 2);
            var written = await downloader.RunAsync(plan, targetFile, null);
            Assert.True(File.Exists(targetFile));
            Assert.Equal(65, written);
            Assert.Equal(65, new FileInfo(targetFile).Length);
            Assert.Equal(0, server.Hits("/v720/init.mp4"));
            Assert.Equal(0, server.Hits("/v720/1.m4s"));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private sealed class RouteServer : IDisposable
    {
        private HttpListener _listener;
        private readonly Dictionary<string, byte[]> _routes;
        private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, TimeSpan> _delays = new(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private string _prefix = "";
        public Func<HttpListenerRequest, int?>? StatusOverride { get; set; }

        public RouteServer(Dictionary<string, byte[]> routes)
        {
            _routes = routes;
            HttpListener? listener = null;
            for (var attempt = 0; attempt < 10; attempt++)
            {
                int port;
                using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
                {
                    probe.Start();
                    port = ((IPEndPoint)probe.LocalEndpoint).Port;
                    probe.Stop();
                }
                _prefix = $"http://127.0.0.1:{port}/";
                var candidate = new HttpListener();
                candidate.Prefixes.Add(_prefix);
                try
                {
                    candidate.Start();
                    listener = candidate;
                    break;
                }
                catch (Exception) when (attempt < 9)
                {
                    try { candidate.Close(); } catch { }
                    Thread.Sleep(20);
                }
            }
            _listener = listener ?? throw new InvalidOperationException("Could not start HttpListener on any available port.");
            _loop = Task.Run(LoopAsync);
        }

        public Uri Uri(string path) => new(_prefix + path.TrimStart('/'));

        public int Hits(string path) => _hits.TryGetValue(path, out var hits) ? hits : 0;

        public void SetDelay(string path, TimeSpan delay) => _delays[path] = delay;

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => HandleAsync(ctx));
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url!.AbsolutePath;
                var isHead = ctx.Request.HttpMethod == "HEAD";
                if (!isHead)
                {
                    _hits.AddOrUpdate(path, 1, (_, current) => current + 1);
                    if (_delays.TryGetValue(path, out var delay) && delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay);
                    }
                }
                if (StatusOverride?.Invoke(ctx.Request) is { } overrideCode && overrideCode != 200)
                {
                    ctx.Response.StatusCode = overrideCode;
                    ctx.Response.Close();
                    return;
                }
                if (!_routes.TryGetValue(path, out var body))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = path.EndsWith(".mpd") ? "application/dash+xml"
                    : path.EndsWith(".mp4") || path.EndsWith(".m4s") || path.EndsWith(".m4a")
                        ? "video/mp4"
                        : "application/octet-stream";
                ctx.Response.ContentLength64 = body.Length;
                if (!isHead) ctx.Response.OutputStream.Write(body, 0, body.Length);
                ctx.Response.Close();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _loop.Wait(1000); } catch { }
        }
    }
}
