using System.Net;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Security;

namespace Gannet.Core.Tests.EngineTests;

public sealed class MediaMotwFinalizationTests
{
    [Fact]
    public async Task Hls_PublishesWithMotwAndRemovesPart()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var segment = Encoding.UTF8.GetBytes("hls-segment");
            var uri = new Uri("https://example.org/segment.ts");
            var media = new HlsMedia([new HlsSegment(uri, 0, null, null, null)], null, null, null, null, 0, 1);
            var plan = new HlsPlan(uri, uri, media, null, segment.Length, "");
            using var http = new HttpClient(new StubHandler(segment));
            var downloader = new HlsDownloader(http, 1,
                verifier: new IntegrityVerifier(new SafeFileGuard(), new MotwWriter()));
            var target = Path.Combine(root, "video.ts");

            var written = await downloader.RunAsync(plan, target, null);

            Assert.Equal(segment.Length, written);
            Assert.Equal(segment, await File.ReadAllBytesAsync(target));
            Assert.False(File.Exists(target + ".part"));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(target));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Hls_MotwFailurePreservesTargetAndCleansPart()
    {
        var root = NewRoot();
        try
        {
            var segment = Encoding.UTF8.GetBytes("hls-segment");
            var uri = new Uri("https://example.org/segment.ts");
            var media = new HlsMedia([new HlsSegment(uri, 0, null, null, null)], null, null, null, null, 0, 1);
            var plan = new HlsPlan(uri, uri, media, null, segment.Length, "");
            using var http = new HttpClient(new StubHandler(segment));
            var downloader = new HlsDownloader(http, 1,
                verifier: new IntegrityVerifier(new SafeFileGuard(), new FailedMotwWriter()));
            var target = Path.Combine(root, "video.ts");
            await File.WriteAllTextAsync(target, "old");

            await Assert.ThrowsAsync<IOException>(() => downloader.RunAsync(plan, target, null));

            Assert.Equal("old", await File.ReadAllTextAsync(target));
            Assert.False(File.Exists(target + ".part"));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task TextTrack_PublishesWithMotwAndRemovesPart()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var subtitle = "WEBVTT\n\n00:00.000 --> 00:01.000\nhello\n";
            var uri = new Uri("https://example.org/subtitle.vtt");
            var plan = new TextTrackPlan(uri, "en", ".vtt", "text", [new TextTrackPart(uri)]);
            using var http = new HttpClient(new StubHandler(Encoding.UTF8.GetBytes(subtitle)));
            var downloader = new TextTrackDownloader(http,
                verifier: new IntegrityVerifier(new SafeFileGuard(), new MotwWriter()));
            var target = Path.Combine(root, "subtitle.vtt");

            await downloader.RunAsync(plan, target);

            Assert.Contains("hello", await File.ReadAllTextAsync(target), StringComparison.Ordinal);
            Assert.False(File.Exists(target + ".part"));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(target));
        }
        finally { Delete(root); }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-media-motw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
    private static void Delete(string root) { try { Directory.Delete(root, true); } catch { } }

    private sealed class StubHandler(byte[] payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            return Task.FromResult(response);
        }
    }

    private sealed class FailedMotwWriter : IMotwWriter
    {
        public Task<MotwWriteResult> WriteInternetZoneAsync(string filePath, Uri? hostUrl = null,
            Uri? referrerUrl = null, CancellationToken ct = default)
            => Task.FromResult(new MotwWriteResult(MotwWriteStatus.Failed, "denied"));
        public Task<int?> ReadZoneIdAsync(string filePath, CancellationToken ct = default) => Task.FromResult<int?>(null);
    }
}
