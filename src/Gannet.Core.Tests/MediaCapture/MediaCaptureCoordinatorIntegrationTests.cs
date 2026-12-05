using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.MediaCapture;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.MediaCapture;

internal sealed class MediaServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private readonly ConcurrentDictionary<string, (byte[] Bytes, string Type, string? ETag)> _routes = new();
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.OrdinalIgnoreCase);

    public MediaServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }
    public Uri Uri(string path) => new($"http://127.0.0.1:{Port}{path}");
    public void Add(string path, string text, string type = "application/octet-stream", string? etag = null)
        => Add(path, Encoding.UTF8.GetBytes(text), type, etag);
    public void Add(string path, byte[] bytes, string type, string? etag = null)
        => _routes[path] = (bytes, type, etag);
    public int Hits(string path) => _hits.TryGetValue(path, out var n) ? n : 0;

    private async Task ServeAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[16384];
                var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                var text = Encoding.ASCII.GetString(buffer, 0, read);
                var parts = text.Split('\r')[0].Split(' ');
                var isHead = parts[0].Equals("HEAD", StringComparison.OrdinalIgnoreCase);
                var path = parts.Length > 1 ? parts[1] : "/";
                _hits.AddOrUpdate(path, 1, (_, n) => n + 1);
                if (!_routes.TryGetValue(path, out var response))
                {
                    await WriteAsync(stream, "HTTP/1.1 404 Not Found", Array.Empty<byte>(), "application/octet-stream", null);
                    return;
                }
                var ifNoneMatch = text.Split('\n')
                    .FirstOrDefault(l => l.TrimStart().StartsWith("If-None-Match:", StringComparison.OrdinalIgnoreCase))
                    ?.Split(':', 2)[1].Trim().Trim('"');
                if (response.ETag is not null && ifNoneMatch == response.ETag)
                {
                    await WriteAsync(stream, "HTTP/1.1 304 Not Modified", Array.Empty<byte>(), response.Type, response.ETag);
                    return;
                }
                await WriteAsync(stream, "HTTP/1.1 200 OK", isHead ? Array.Empty<byte>() : response.Bytes, response.Type, response.ETag);
            }
        }
        catch { }
    }

    private static async Task WriteAsync(NetworkStream stream, string status, byte[] body, string type, string? etag)
    {
        var header = status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                     (etag is null ? "" : "\r\nETag: \"" + etag + "\"") + "\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
        if (body.Length > 0) await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class MediaCaptureCoordinatorIntegrationTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp52-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static MediaCaptureCoordinator NewCoordinator(IFfmpegRemuxer remuxer, IHybridDownloadRouter? router = null,
        HttpClient? client = null)
        => new(remuxer, router, client, null, null, null, new UrlValidationContext(UrlSourceKind.UserTypedDirect));

    private static async Task<(FfmpegRemuxer Remuxer, byte[] Payload)> VerifiedRemuxerAsync(string root)
    {
        var binary = Path.Combine(root, "tool.bin");
        var binaryBytes = Encoding.ASCII.GetBytes("wp52-verified-tool");
        await File.WriteAllBytesAsync(binary, binaryBytes);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binaryBytes));
        return (new FfmpegRemuxer(binary, hash, new CopyFirstInputRunner()), binaryBytes);
    }

    [Fact]
    public async Task ProgressiveMp4_InspectsAndRoutesThroughHardenedRouter()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = new MediaServer();
        var payload = new byte[512 * 1024];
        RandomNumberGenerator.Fill(payload);
        server.Add("/video.mp4", payload, "video/mp4");
        var root = NewRoot();
        try
        {
            using var client = new HttpClient();
            var (remuxer, _) = await VerifiedRemuxerAsync(root);
            var router = new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
                new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }),
                new MotwWriter(), new HostThrottleRegistry());
            var coordinator = NewCoordinator(remuxer, router, client);
            var uri = server.Uri("/video.mp4");

            var inspection = await coordinator.InspectAsync(uri, UrlSourceKind.UserTypedDirect);
            Assert.True(inspection.IsSuccess, inspection.UserMessage);
            Assert.Equal(MediaContainerKind.Mp4, inspection.ContainerKind);
            Assert.Single(inspection.Qualities);

            var result = await coordinator.DownloadAsync(new MediaDownloadRequest(uri, Guid.NewGuid(), root,
                "video.mp4", inspection.Qualities[0]));
            Assert.True(result.IsSuccess, result.UserMessage);
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.FinalFilePath!));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task HlsEndToEnd_FetchesSegmentsRemuxesAndAppliesMotw()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = new MediaServer();
        var segments = Enumerable.Range(0, 4).Select(_ => RandomNumberGenerator.GetBytes(1024)).ToArray();
        for (var i = 0; i < 4; i++) server.Add($"/seg{i}.ts", segments[i], "video/mp2t");
        server.Add("/master.m3u8", """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=2000000,RESOLUTION=1920x1080
            1080.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=600000,RESOLUTION=854x480
            480.m3u8
            """, "application/vnd.apple.mpegurl");
        foreach (var name in new[] { "1080", "480" })
            server.Add($"/{name}.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:10\n" +
                string.Concat(Enumerable.Range(0, 4).Select(i => $"#EXTINF:10,\nseg{i}.ts\n")) + "#EXT-X-ENDLIST\n",
                "application/vnd.apple.mpegurl");

        var root = NewRoot();
        try
        {
            using var client = new HttpClient();
            var (remuxer, _) = await VerifiedRemuxerAsync(root);
            var coordinator = NewCoordinator(remuxer, null, client);
            var uri = server.Uri("/master.m3u8");
            var inspection = await coordinator.InspectAsync(uri, UrlSourceKind.UserTypedDirect);
            Assert.True(inspection.IsSuccess, inspection.UserMessage);
            Assert.Equal(new[] { 1080, 480 }, inspection.Qualities.Select(q => q.Height!.Value));
            Assert.Equal(MediaContainerKind.Hls, inspection.ContainerKind);

            var result = await coordinator.DownloadAsync(new MediaDownloadRequest(uri, Guid.NewGuid(), root,
                "hls-output.mp4", inspection.Qualities[0]));
            Assert.True(result.IsSuccess, result.UserMessage);
            Assert.Equal(segments.SelectMany(s => s).ToArray(), await File.ReadAllBytesAsync(result.FinalFilePath!));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
            Assert.Empty(Directory.GetDirectories(root, ".rdm-media-*"));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task DashEndToEnd_VideoAndAudioTracksDownloadedAndRemuxed()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = new MediaServer();
        var video = RandomNumberGenerator.GetBytes(2048);
        var audio = RandomNumberGenerator.GetBytes(512);
        server.Add("/video.m4s", video, "video/mp4");
        server.Add("/audio.m4s", audio, "audio/mp4");
        server.Add("/v-init.mp4", new byte[] { 1 }, "video/mp4");
        server.Add("/a-init.mp4", new byte[] { 2 }, "audio/mp4");
        server.Add("/stream.mpd", """
            <MPD mediaPresentationDuration="PT10S">
              <Period>
                <AdaptationSet mimeType="video/mp4">
                  <SegmentTemplate timescale="1000" duration="10000" initialization="v-init.mp4" media="video.m4s"/>
                  <Representation id="v" width="1920" height="1080" bandwidth="4000000"/>
                </AdaptationSet>
                <AdaptationSet mimeType="audio/mp4">
                  <SegmentTemplate timescale="1000" duration="10000" initialization="a-init.mp4" media="audio.m4s"/>
                  <Representation id="a" bandwidth="128000"/>
                </AdaptationSet>
              </Period>
            </MPD>
            """, "application/dash+xml");

        var root = NewRoot();
        try
        {
            using var client = new HttpClient();
            var (remuxer, _) = await VerifiedRemuxerAsync(root);
            var coordinator = NewCoordinator(remuxer, null, client);
            var uri = server.Uri("/stream.mpd");
            var inspection = await coordinator.InspectAsync(uri, UrlSourceKind.UserTypedDirect);
            Assert.True(inspection.IsSuccess, inspection.UserMessage);
            Assert.Equal(MediaContainerKind.Dash, inspection.ContainerKind);
            Assert.Contains(inspection.Qualities, q => q.IsAudioOnly);

            var videoQuality = inspection.Qualities.First(q => q.Video is not null);
            var result = await coordinator.DownloadAsync(new MediaDownloadRequest(uri, Guid.NewGuid(), root,
                "dash-output.mp4", videoQuality));
            Assert.True(result.IsSuccess, result.UserMessage);
            Assert.True(server.Hits("/video.m4s") >= 1);
            Assert.True(server.Hits("/audio.m4s") >= 1);
            Assert.Equal(video, await File.ReadAllBytesAsync(result.FinalFilePath!));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
            Assert.Empty(Directory.GetDirectories(root, ".rdm-media-*"));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task DrmEndToEnd_BothInspectionAndDownloadRefuseWithoutFetchingSegments()
    {
        using var server = new MediaServer();
        server.Add("/protected.mpd", """
            <MPD><Period><AdaptationSet>
              <ContentProtection schemeIdUri="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed"/>
              <SegmentTemplate timescale="1000" duration="10000" media="secret.m4s"/>
              <Representation id="v" width="1920" height="1080" bandwidth="4000000"/>
            </AdaptationSet></Period></MPD>
            """, "application/dash+xml");
        server.Add("/protected.m3u8", """
            #EXTM3U
            #EXT-X-KEY:METHOD=SAMPLE-AES,URI="https://keys.example.test/k"
            #EXTINF:10,
            secret.ts
            """, "application/vnd.apple.mpegurl");
        server.Add("/secret.m4s", new byte[] { 7 }, "video/mp4");
        server.Add("/secret.ts", new byte[] { 7 }, "video/mp2t");

        var root = NewRoot();
        try
        {
            using var client = new HttpClient();
            var (remuxer, _) = await VerifiedRemuxerAsync(root);
            var coordinator = NewCoordinator(remuxer, null, client);
            foreach (var path in new[] { "/protected.mpd", "/protected.m3u8" })
            {
                var uri = server.Uri(path);
                var inspection = await coordinator.InspectAsync(uri, UrlSourceKind.UserTypedDirect);
                Assert.False(inspection.IsSuccess);
                Assert.Equal("ERR_DRM_PROTECTED", inspection.ErrorCode);
                Assert.Contains("does not bypass DRM", inspection.UserMessage!, StringComparison.Ordinal);

                var download = await coordinator.DownloadAsync(new MediaDownloadRequest(uri, Guid.NewGuid(), root, "out.mp4"));
                Assert.False(download.IsSuccess);
                Assert.Equal("ERR_DRM_PROTECTED", download.ErrorCode);
            }
            Assert.Equal(0, server.Hits("/secret.m4s"));
            Assert.Equal(0, server.Hits("/secret.ts"));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private sealed class CopyFirstInputRunner : IProcessRunner
    {
        public async Task<ProcessRunResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            TimeSpan timeout, ILogRedactor redactor, CancellationToken ct)
        {
            var index = arguments.ToList().IndexOf("-i");
            var input = arguments[index + 1];
            var bytes = await File.ReadAllBytesAsync(input, ct);
            await File.WriteAllBytesAsync(arguments[^1], bytes, ct);
            return new ProcessRunResult(0, string.Empty, false);
        }
    }
}
