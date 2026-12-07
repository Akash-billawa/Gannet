using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class HlsPlaylistTests
{
    [Fact]
    public void Master_Lists_Variants_With_Bandwidth()
    {
        var text = """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360,CODECS="avc1.4d401e,mp4a.40.2"
            low/index.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=2400000,RESOLUTION=1280x720
            high/index.m3u8
            """;
        var variants = HlsPlaylist.ParseMaster(text, new Uri("https://cdn.test/master.m3u8"));
        Assert.Equal(2, variants.Count);
        Assert.Equal(800000, variants[0].Bandwidth);
        Assert.Equal("640x360", variants[0].Resolution);
        Assert.Equal("https://cdn.test/high/index.m3u8", variants[1].Uri.AbsoluteUri);
    }

    [Fact]
    public void Master_Parses_Ext_X_Media_Audio_Tracks_And_Links_Variants()
    {
        var text = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio-default",NAME="English",DEFAULT=YES,URI="audio/128k/index.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=2400000,RESOLUTION=1920x1080,CODECS="avc1.640028",AUDIO="audio-default"
            video/1080p/index.m3u8
            """;
        var variants = HlsPlaylist.ParseMaster(text, new Uri("https://cdn.test/master.m3u8"));
        Assert.Single(variants);
        Assert.Equal("https://cdn.test/video/1080p/index.m3u8", variants[0].Uri.AbsoluteUri);
        Assert.NotNull(variants[0].AudioUri);
        Assert.Equal("https://cdn.test/audio/128k/index.m3u8", variants[0].AudioUri!.AbsoluteUri);
    }

    [Fact]
    public void Media_Parses_Map_Key_ByteRange_And_Sequence()
    {
        var text = """
            #EXTM3U
            #EXT-X-VERSION:7
            #EXT-X-TARGETDURATION:6
            #EXT-X-MEDIA-SEQUENCE:42
            #EXT-X-MAP:URI="init.mp4",BYTERANGE="720@0"
            #EXT-X-KEY:METHOD=AES-128,URI="../keys/a.bin",IV=0x000102030405060708090A0B0C0D0E0F
            #EXTINF:6.0,
            #EXT-X-BYTERANGE:1000@100
            seg1.m4s
            #EXTINF:6.0,
            seg2.m4s
            #EXT-X-ENDLIST
            """;
        var media = HlsPlaylist.ParseMedia(text, new Uri("https://cdn.test/v1/media.m3u8"));
        Assert.True(media.IsFmp4);
        Assert.Equal("https://cdn.test/v1/init.mp4", media.MapUri!.AbsoluteUri);
        Assert.Equal(720, media.MapRangeLength);
        Assert.Equal(42, media.Segments[0].Sequence);
        Assert.Equal(43, media.Segments[1].Sequence);
        Assert.Equal(100, media.Segments[0].RangeStart);
        Assert.Equal(1000, media.Segments[0].RangeLength);
        Assert.Null(media.Segments[1].RangeStart);
        Assert.Equal("https://cdn.test/keys/a.bin", media.Segments[0].Key!.Uri!.AbsoluteUri);
        Assert.Equal(Convert.FromHexString("000102030405060708090A0B0C0D0E0F"), media.Segments[0].Key!.Iv);
    }

    [Fact]
    public void SAMPLE_AES_Is_Rejected_As_Drm()
    {
        var text = """
            #EXTM3U
            #EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://key",KEYFORMAT="com.apple.streamingkeydelivery"
            #EXTINF:4,
            seg.ts
            """;
        Assert.Throws<HlsDrmException>(() => HlsPlaylist.ParseMedia(text, new Uri("https://cdn.test/x.m3u8")));
    }

    [Fact]
    public void NonIdentity_KeyFormat_Is_Rejected_As_Drm()
    {
        var text = """
            #EXTM3U
            #EXT-X-KEY:METHOD=AES-128,URI="https://widevine.test/key",KEYFORMAT="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed"
            #EXTINF:4,
            seg.ts
            """;
        Assert.Throws<HlsDrmException>(() => HlsPlaylist.ParseMedia(text, new Uri("https://cdn.test/x.m3u8")));
    }

    [Fact]
    public async Task Downloads_Aes128_Segments_And_Decrypts()
    {
        var plain1 = Encoding.UTF8.GetBytes(new string('A', 3000));
        var plain2 = Encoding.UTF8.GetBytes(new string('B', 5000));
        var key = RandomNumberGenerator.GetBytes(16);
        var iv = Convert.FromHexString("101112131415161718191A1B1C1D1E1F");
        var enc1 = Encrypt(plain1, key, iv);
        var enc2 = Encrypt(plain2, key, iv);

        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/playlist.m3u8"] = Encoding.UTF8.GetBytes($"""
                #EXTM3U
                #EXT-X-VERSION:3
                #EXT-X-TARGETDURATION:4
                #EXT-X-MEDIA-SEQUENCE:0
                #EXT-X-KEY:METHOD=AES-128,URI="key.bin",IV=0x{Convert.ToHexString(iv).ToLowerInvariant()}
                #EXTINF:4,
                seg0.ts
                #EXTINF:4,
                seg1.ts
                #EXT-X-ENDLIST
                """),
            ["/key.bin"] = key,
            ["/seg0.ts"] = enc1,
            ["/seg1.ts"] = enc2
        });
        using var client = new HttpClient();
        var plan = await HlsDownloader.PrepareAsync(client, server.Uri("/playlist.m3u8"));
        Assert.Equal(".ts", HlsDownloader.ContainerExtension(plan.Media));
        Assert.Equal(enc1.Length + enc2.Length, plan.TotalBytes);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-{Guid.NewGuid():N}.ts");
        try
        {
            var downloader = new HlsDownloader(client, connections: 2);
            var written = await downloader.RunAsync(plan, target, null);
            Assert.Equal(plain1.Length + plain2.Length, written);
            Assert.Equal(plain1.Concat(plain2).ToArray(), await File.ReadAllBytesAsync(target));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Fmp4_Map_Is_Prepended()
    {
        var init = Encoding.UTF8.GetBytes("INIT-BOX");
        var seg1 = Encoding.UTF8.GetBytes("SEGMENT-ONE");
        var seg2 = Encoding.UTF8.GetBytes("SEGMENT-TWO");
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/master.m3u8"] = Encoding.UTF8.GetBytes("""
                #EXTM3U
                #EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=1280x720
                media.m3u8
                """),
            ["/media.m3u8"] = Encoding.UTF8.GetBytes("""
                #EXTM3U
                #EXT-X-VERSION:7
                #EXT-X-TARGETDURATION:4
                #EXT-X-MAP:URI="init.mp4"
                #EXTINF:4,
                seg1.m4s
                #EXTINF:4,
                seg2.m4s
                #EXT-X-ENDLIST
                """),
            ["/init.mp4"] = init,
            ["/seg1.m4s"] = seg1,
            ["/seg2.m4s"] = seg2
        });
        using var client = new HttpClient();
        var plan = await HlsDownloader.PrepareAsync(client, server.Uri("/master.m3u8"));
        Assert.Equal(".mp4", HlsDownloader.ContainerExtension(plan.Media));
        Assert.Equal("1280x720", plan.Variant);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-{Guid.NewGuid():N}.mp4");
        try
        {
            var downloader = new HlsDownloader(client, connections: 2);
            await downloader.RunAsync(plan, target, null);
            Assert.Equal(init.Concat(seg1).Concat(seg2).ToArray(), await File.ReadAllBytesAsync(target));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Interrupted_Run_Resumes_Without_Refetching_Completed_Segments()
    {
        var segments = new[]
        {
            Encoding.UTF8.GetBytes("HLS-SEGMENT-ONE-0123456789"),
            Encoding.UTF8.GetBytes("HLS-SEGMENT-TWO-0123456789"),
            Encoding.UTF8.GetBytes("HLS-SEGMENT-THREE-0123456789"),
            Encoding.UTF8.GetBytes("HLS-SEGMENT-FOUR-0123456789")
        };
        var playlist = new StringBuilder()
            .AppendLine("#EXTM3U")
            .AppendLine("#EXT-X-VERSION:3")
            .AppendLine("#EXT-X-TARGETDURATION:4");
        for (var i = 0; i < segments.Length; i++)
        {
            playlist.AppendLine("#EXTINF:4,").AppendLine($"seg{i + 1}.ts");
        }
        playlist.AppendLine("#EXT-X-ENDLIST");

        var routes = new Dictionary<string, byte[]>
        {
            ["/media.m3u8"] = Encoding.UTF8.GetBytes(playlist.ToString())
        };
        for (var i = 0; i < segments.Length; i++) routes[$"/seg{i + 1}.ts"] = segments[i];
        using var handler = new FirstSegmentHoldHandler(routes);
        using var client = new HttpClient(handler);
        var manifestUri = new Uri("https://media.test/media.m3u8");
        var plan = await HlsDownloader.PrepareAsync(client, manifestUri);
        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-resume-{Guid.NewGuid():N}.ts");
        var work = Path.Combine(Path.GetTempPath(), $"gannet-hls-resume-work-{Guid.NewGuid():N}");
        try
        {
            using (var cts = new CancellationTokenSource())
            {
                // The held GETs make the interruption deterministic regardless of test-runner scheduling.
                var run = new HlsDownloader(client, connections: 1)
                    .RunAsync(plan, target, null, work, cts.Token);
                await WaitUntilAsync(
                    () => Directory.Exists(work) && Directory.EnumerateFiles(work, "v_*.seg").Any(),
                    "no HLS segment completed before cancel");
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            }

            Assert.False(File.Exists(target));
            var completed = Enumerable.Range(0, segments.Length)
                .Where(i => File.Exists(Path.Combine(work, $"v_{i + 1:D6}.seg")))
                .ToList();
            Assert.NotEmpty(completed);
            Assert.True(completed.Count < segments.Length);
            var hitsAfterCancel = completed.ToDictionary(
                i => $"/seg{i + 1}.ts",
                i => handler.Hits($"/seg{i + 1}.ts"),
                StringComparer.OrdinalIgnoreCase);

            handler.ServeAll();
            // Re-prepare like an app restart would; the identical plan must
            // keep the saved parts instead of invalidating them.
            var resumedPlan = await HlsDownloader.PrepareAsync(client, manifestUri);
            var written = await new HlsDownloader(client, connections: 1)
                .RunAsync(resumedPlan, target, null, work);

            Assert.Equal(segments.Sum(segment => (long)segment.Length), written);
            Assert.Equal(segments.SelectMany(segment => segment).ToArray(), await File.ReadAllBytesAsync(target));
            foreach (var pair in hitsAfterCancel)
            {
                Assert.Equal(pair.Value, handler.Hits(pair.Key));
            }
            Assert.False(Directory.Exists(work));
        }
        finally
        {
            try { File.Delete(target); } catch { }
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void ContainerExtension_Prefers_Mp4_When_Requested()
    {
        var ts = new HlsMedia(Array.Empty<HlsSegment>(), null, null, null, null, 0, 0);
        var fmp4 = ts with { MapUri = new Uri("https://cdn.test/init.mp4") };
        Assert.Equal(".ts", HlsDownloader.ContainerExtension(ts));
        Assert.Equal(".mp4", HlsDownloader.ContainerExtension(ts, preferMp4: true));
        Assert.Equal(".mp4", HlsDownloader.ContainerExtension(ts, hasAudio: true));
        Assert.Equal(".mp4", HlsDownloader.ContainerExtension(fmp4));
        Assert.Equal(".mp4", HlsDownloader.ContainerExtension(fmp4, preferMp4: true));
    }

    [Fact]
    public async Task Ts_Plan_To_Mp4_Target_Is_Remuxed()
    {
        var ts = await File.ReadAllBytesAsync(MediaFixturePath);
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/media.m3u8"] = Encoding.UTF8.GetBytes("""
                #EXTM3U
                #EXT-X-VERSION:3
                #EXT-X-TARGETDURATION:4
                #EXT-X-MEDIA-SEQUENCE:0
                #EXTINF:2,
                seg0.ts
                #EXT-X-ENDLIST
                """),
            ["/seg0.ts"] = ts
        });
        using var client = new HttpClient();
        var plan = await HlsDownloader.PrepareAsync(client, server.Uri("/media.m3u8"));
        Assert.Equal(".ts", HlsDownloader.ContainerExtension(plan.Media));
        if (!DashMuxer.CanRemuxToMp4()) return; // FFmpeg ships with the app.

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-remux-{Guid.NewGuid():N}.mp4");
        try
        {
            var written = await new HlsDownloader(client, connections: 1).RunAsync(plan, target, null);
            Assert.True(written > 0);
            Assert.True(File.Exists(target));
            Assert.True(DashMuxer.LooksLikeMp4(target));
            Assert.False(File.Exists(target + ".part"));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task Ts_Plan_Without_Remux_Fails_Before_Download()
    {
        var ts = await File.ReadAllBytesAsync(MediaFixturePath);
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/media.m3u8"] = Encoding.UTF8.GetBytes("""
                #EXTM3U
                #EXT-X-VERSION:3
                #EXT-X-TARGETDURATION:4
                #EXT-X-MEDIA-SEQUENCE:0
                #EXTINF:2,
                seg0.ts
                #EXT-X-ENDLIST
                """),
            ["/seg0.ts"] = ts
        });
        using var client = new HttpClient();
        var plan = await HlsDownloader.PrepareAsync(client, server.Uri("/media.m3u8"));

        var target = Path.Combine(Path.GetTempPath(), $"gannet-hls-remux-{Guid.NewGuid():N}.mp4");
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new HlsDownloader(client, connections: 1)
                    .RunAsync(plan, target, null, null, default, allowRemux: false));
            Assert.Contains("FFmpeg", error.Message);
            Assert.Equal(0, server.Hits("/seg0.ts"));
            Assert.False(File.Exists(target));
            Assert.False(File.Exists(target + ".part"));
        }
        finally
        {
            try { File.Delete(target); } catch { }
        }
    }

    [Fact]
    public async Task HlsDownloader_AudioOnly_Parses_Master_And_Downloads_Audio_Track()
    {
        var master = """
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",DEFAULT=YES,URI="audio.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=1280000,RESOLUTION=1280x720,AUDIO="audio"
            video.m3u8
            """;
        var audioPlaylist = """
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-TARGETDURATION:2
            #EXTINF:2,
            a0.aac
            #EXTINF:2,
            a1.aac
            #EXT-X-ENDLIST
            """;
        using var server = new RouteServer(new Dictionary<string, byte[]>
        {
            ["/master.m3u8"] = Encoding.UTF8.GetBytes(master),
            ["/audio.m3u8"] = Encoding.UTF8.GetBytes(audioPlaylist),
            ["/a0.aac"] = new byte[50],
            ["/a1.aac"] = new byte[50],
            ["/video.m3u8"] = Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-ENDLIST\n")
        });
        using var client = new HttpClient();
        var plan = await HlsDownloader.PrepareAsync(client, server.Uri("/master.m3u8"), audioOnly: true);
        Assert.True(plan.IsAudioOnly);
        Assert.Equal("Audio", plan.Variant);
        Assert.Equal(100, plan.TotalBytes);

        var tempTarget = Path.Combine(Path.GetTempPath(), $"gannet-hls-audio-{Guid.NewGuid():N}.aac");
        try
        {
            var downloader = new HlsDownloader(client, connections: 2);
            var written = await downloader.RunAsync(plan, tempTarget, null);
            Assert.Equal(100, written);
            Assert.True(File.Exists(tempTarget));
            Assert.Equal(100, new FileInfo(tempTarget).Length);
            Assert.Equal(0, server.Hits("/video.m3u8"));
        }
        finally
        {
            try { File.Delete(tempTarget); } catch { }
        }
    }

    [SkippableFact]
    public void DashMuxer_CanExtractAudio_Is_Available()
    {
        if (!DashMuxer.CanExtractAudio()) throw Xunit.Sdk.SkipException.ForSkip("FFmpeg not detected in this environment.");
        Assert.True(DashMuxer.CanExtractAudio(), "FFmpeg should be detected and available for audio extraction");
    }

    [SkippableFact]
    public void DashMuxer_ExtractAudio_Extracts_Mp3_From_Ts_Sample()
    {
        if (!DashMuxer.CanExtractAudio()) throw Xunit.Sdk.SkipException.ForSkip("FFmpeg not detected in this environment.");
        Assert.True(DashMuxer.CanExtractAudio(), "FFmpeg should be detected");
        Assert.True(File.Exists(MediaFixturePath), "Media fixture must exist");
        var outMp3 = Path.Combine(Path.GetTempPath(), $"test_extract_{Guid.NewGuid():N}.mp3");
        try
        {
            var ok = DashMuxer.ExtractAudio(MediaFixturePath, outMp3);
            Assert.True(ok);
            Assert.True(File.Exists(outMp3));
            Assert.True(new FileInfo(outMp3).Length > 0);
        }
        finally
        {
            try { File.Delete(outMp3); } catch { }
        }
    }

    private static string MediaFixturePath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Media", "hls-sample.ts");

    private static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, message);
            await Task.Delay(20);
        }
    }

    private static byte[] Encrypt(byte[] plain, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(plain, 0, plain.Length);
    }

    private sealed class FirstSegmentHoldHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _routes;
        private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.OrdinalIgnoreCase);
        private int _segmentGetStarted;
        private volatile bool _serveAll;

        public FirstSegmentHoldHandler(Dictionary<string, byte[]> routes) => _routes = routes;

        public void ServeAll() => _serveAll = true;

        public int Hits(string path) => _hits.TryGetValue(path, out var hits) ? hits : 0;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (!_routes.TryGetValue(path, out var body))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            var isSegment = !string.Equals(path, "/media.m3u8", StringComparison.Ordinal);
            if (isSegment && request.Method == HttpMethod.Get && request.Headers.Range is null)
            {
                _hits.AddOrUpdate(path, 1, (_, current) => current + 1);
                if (!_serveAll && Interlocked.Exchange(ref _segmentGetStarted, 1) == 1)
                    await Task.Delay(Timeout.Infinite, ct);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }
    }

    private sealed class RouteServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly Dictionary<string, byte[]> _routes;
        private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, TimeSpan> _delays = new(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly string _prefix;

        public RouteServer(Dictionary<string, byte[]> routes)
        {
            _routes = routes;
            _listener = LoopbackListenerBinder.Bind("/", out _prefix);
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
                if (!_routes.TryGetValue(path, out var body))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = path.EndsWith(".m3u8") ? "application/vnd.apple.mpegurl"
                    : path.EndsWith(".mp4") || path.EndsWith(".m4s") ? "video/mp4" : "application/octet-stream";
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
