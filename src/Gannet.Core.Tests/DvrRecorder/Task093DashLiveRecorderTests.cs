using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests.DvrRecorder;

// TASK 0.93 (F15) live DASH: the recorder re-reads a dynamic MPD and appends
// only segments that are new for it. The fixture's window grows on every
// manifest request, so repeated windows prove de-duplication by Number.
[Collection("LoopbackSerial")]
public sealed class Task093DashLiveRecorderTests : IDisposable
{
    private readonly string _dir;

    public Task093DashLiveRecorderTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dvr093-dash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Target(string name) => Path.Combine(_dir, name);

    [Fact]
    public async Task AppendsOnlyNewSegmentsAndStopsAtMaxDuration()
    {
        using var fixture = new DashLiveFixture();
        using var http = new HttpClient();
        var target = Target("live.mp4");
        var result = await new DashLiveRecorder(http).RecordLiveAsync(
            fixture.ManifestUri, target, videoId: null, audioId: null,
            refreshInterval: TimeSpan.FromSeconds(1),
            maxDuration: TimeSpan.FromSeconds(3),
            progress: null, ct: CancellationToken.None);

        Assert.Equal("dash", result.Kind);
        Assert.Equal("max_duration", result.StopReason);
        Assert.True(result.SegmentCount >= 2, "expected at least two appended segments");
        Assert.True(fixture.ManifestRequests >= 2);
        Assert.Contains("video-only", result.Note);
        var bytes = await File.ReadAllBytesAsync(target);
        Assert.Equal(DashLiveFixture.InitBytes.Length + DashLiveFixture.SegmentBytes * result.SegmentCount,
            bytes.Length);
        Assert.Equal(DashLiveFixture.InitBytes, bytes[..DashLiveFixture.InitBytes.Length]);
        // The file grew while recording: one init + one block per segment.
        Assert.True(result.Bytes >= bytes.Length);
    }

    [Fact]
    public async Task UserCancelStopsAndKeepsThePartialFile()
    {
        using var fixture = new DashLiveFixture();
        using var http = new HttpClient();
        var target = Target("cancelled.mp4");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        var result = await new DashLiveRecorder(http).RecordLiveAsync(
            fixture.ManifestUri, target, videoId: null, audioId: null,
            refreshInterval: TimeSpan.FromSeconds(1),
            maxDuration: TimeSpan.FromSeconds(30),
            progress: null, ct: cts.Token);

        Assert.Equal("user_stop", result.StopReason);
        Assert.True(result.SegmentCount >= 1);
        Assert.True(new FileInfo(target).Length > DashLiveFixture.InitBytes.Length);
    }

    [Fact]
    public async Task ManifestTurningStaticEndsTheRecording()
    {
        using var fixture = new DashLiveFixture { StaticAfterRequests = 2 };
        using var http = new HttpClient();
        var target = Target("static.mp4");
        var result = await new DashLiveRecorder(http).RecordLiveAsync(
            fixture.ManifestUri, target, videoId: null, audioId: null,
            refreshInterval: TimeSpan.FromSeconds(1),
            maxDuration: TimeSpan.FromSeconds(30),
            progress: null, ct: CancellationToken.None);

        Assert.Equal("manifest_static", result.StopReason);
        Assert.Equal(1, result.SegmentCount);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task UnknownVideoRenditionIsRejectedWithoutRecording()
    {
        using var fixture = new DashLiveFixture();
        using var http = new HttpClient();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new DashLiveRecorder(http).RecordLiveAsync(
                fixture.ManifestUri, Target("missing.mp4"), videoId: "v-does-not-exist", audioId: null,
                refreshInterval: TimeSpan.FromSeconds(1),
                maxDuration: TimeSpan.FromSeconds(5),
                progress: null, ct: CancellationToken.None));
        Assert.Contains("was not found", error.Message);
    }
}

// Minimal local live-DASH origin: every MPD request returns a window with one
// more segment than the last, and segment bodies are fixed-size markers.
internal sealed class DashLiveFixture : IDisposable
{
    public static readonly byte[] InitBytes = Encoding.ASCII.GetBytes("INITDATA");
    public const int SegmentBytes = 7;

    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private int _requests;

    public Uri ManifestUri { get; }
    public int ManifestRequests => Volatile.Read(ref _requests);
    public int StaticAfterRequests { get; init; }

    public DashLiveFixture()
    {
        _listener = LoopbackListenerBinder.Bind("dashlive/", out var prefix);
        ManifestUri = new Uri(prefix + "live.mpd");
        _loop = LoopAsync();
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(ctx), _cts.Token);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "";
            if (path.EndsWith("live.mpd", StringComparison.Ordinal))
            {
                var n = Interlocked.Increment(ref _requests);
                var type = StaticAfterRequests > 0 && n >= StaticAfterRequests ? "static" : "dynamic";
                var repeat = Math.Max(0, n - 1);
                var mpd = $"""
                    <?xml version="1.0"?>
                    <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="{type}" minimumUpdatePeriod="PT1S">
                      <Period>
                        <AdaptationSet contentType="video" mimeType="video/mp4">
                          <Representation id="v1" bandwidth="1000000" codecs="avc1.4d401f">
                            <SegmentTemplate timescale="1" duration="2" startNumber="1"
                              initialization="init.mp4" media="seg-$Number$.m4s">
                              <SegmentTimeline>
                                <S t="0" d="2" r="{repeat}"/>
                              </SegmentTimeline>
                            </SegmentTemplate>
                          </Representation>
                        </AdaptationSet>
                      </Period>
                    </MPD>
                    """;
                await WriteAsync(ctx, Encoding.UTF8.GetBytes(mpd), "application/dash+xml");
                return;
            }
            if (path.EndsWith("init.mp4", StringComparison.Ordinal))
            {
                await WriteAsync(ctx, InitBytes, "video/mp4");
                return;
            }
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.StartsWith("seg-", StringComparison.Ordinal)
                && int.TryParse(name.AsSpan(4), out var number))
            {
                var body = Encoding.ASCII.GetBytes("SEG" + number.ToString("D4"));
                await WriteAsync(ctx, body, "video/mp4");
                return;
            }
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private static async Task WriteAsync(HttpListenerContext ctx, byte[] body, string contentType)
    {
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = contentType;
        ctx.Response.ContentLength64 = body.Length;
        await ctx.Response.OutputStream.WriteAsync(body);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _loop.Wait(1000); } catch { }
    }
}
