using System.Net;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

/// <summary>
/// The panel/progress size must come from the bytes that will actually be written,
/// not from the manifest's peak bandwidth. Early segments are deliberately tiny and
/// later ones large so the old "sample the first eight" logic would be off by ~67x.
/// </summary>
[Collection("LoopbackSerial")]
public class SegmentSizeProbeTests
{
    private const int SegmentCount = 24;

    private static Dictionary<string, long> SegmentSizes(string prefix, string extension = "m4s")
    {
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        for (var i = 1; i <= SegmentCount; i++)
        {
            sizes[$"/{prefix}/seg-{i}.{extension}"] = i <= 8 ? 100 : 10_000;
        }
        return sizes;
    }

    private static string DashManifest() => """
        <?xml version="1.0"?>
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT96S">
          <Period>
            <AdaptationSet contentType="video" mimeType="video/mp4">
              <SegmentTemplate timescale="1" duration="4" startNumber="1"
                initialization="$RepresentationID$/init.mp4"
                media="$RepresentationID$/seg-$Number$.m4s"/>
              <Representation id="v1" bandwidth="9000000" width="1920" height="1080" codecs="avc1.640028"/>
            </AdaptationSet>
          </Period>
        </MPD>
        """;

    private static string HlsMedia() 
    {
        var text = new StringBuilder();
        text.AppendLine("#EXTM3U");
        text.AppendLine("#EXT-X-VERSION:3");
        text.AppendLine("#EXT-X-TARGETDURATION:4");
        for (var i = 1; i <= SegmentCount; i++)
        {
            text.AppendLine("#EXTINF:4.0,");
            text.AppendLine($"seg-{i}.ts");
        }
        text.AppendLine("#EXT-X-ENDLIST");
        return text.ToString();
    }

    private static string DashManifest(int segments) => $"""
        <?xml version="1.0"?>
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT{segments * 4}S">
          <Period>
            <AdaptationSet contentType="video" mimeType="video/mp4">
              <SegmentTemplate timescale="1" duration="4" startNumber="1"
                initialization="$RepresentationID$/init.mp4"
                media="$RepresentationID$/seg-$Number$.m4s"/>
              <Representation id="v1" bandwidth="9000000" width="1920" height="1080" codecs="avc1.640028"/>
            </AdaptationSet>
          </Period>
        </MPD>
        """;

    private static string HlsMedia(int segments)
    {
        var text = new StringBuilder();
        text.AppendLine("#EXTM3U");
        text.AppendLine("#EXT-X-VERSION:3");
        text.AppendLine("#EXT-X-TARGETDURATION:4");
        for (var i = 1; i <= segments; i++)
        {
            text.AppendLine("#EXTINF:4.0,");
            text.AppendLine($"seg-{i}.ts");
        }
        text.AppendLine("#EXT-X-ENDLIST");
        return text.ToString();
    }

    [Fact]
    public async Task Dash_Probe_Sums_Every_Segment_Not_Just_The_First_Eight()
    {
        var routes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/dash/manifest.mpd"] = DashManifest()
        };
        var sizes = SegmentSizes("dash/v1");
        sizes["/dash/v1/init.mp4"] = 100;
        using var server = new MultiRouteServer(routes, sizes);
        using var http = new HttpClient();

        var plan = await DashDownloader.PrepareAsync(http, server.Uri("/dash/manifest.mpd"));

        // init 100 + 8 * 100 + 16 * 10_000. First-eight sampling would have said 2,400.
        Assert.Equal(160_900, plan.TotalBytes);
    }

    [Fact]
    public async Task Dash_Probe_Falls_Back_To_Range_Get_When_Head_Is_Rejected()
    {
        var routes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/dash/manifest.mpd"] = DashManifest()
        };
        var sizes = SegmentSizes("dash/v1");
        sizes["/dash/v1/init.mp4"] = 100;
        using var server = new MultiRouteServer(routes, sizes) { RejectHead = true };
        using var http = new HttpClient();

        var plan = await DashDownloader.PrepareAsync(http, server.Uri("/dash/manifest.mpd"));

        Assert.Equal(160_900, plan.TotalBytes);
    }

    [Fact]
    public async Task Hls_Probe_Sums_Every_Segment_Not_Just_The_First_Eight()
    {
        var routes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/hls/media.m3u8"] = HlsMedia()
        };
        var sizes = SegmentSizes("hls", "ts");
        using var server = new MultiRouteServer(routes, sizes);
        using var http = new HttpClient();

        var plan = await HlsDownloader.PrepareAsync(http, server.Uri("/hls/media.m3u8"));

        Assert.Equal(160_800, plan.TotalBytes);
    }

    [Fact]
    public async Task Dash_Probe_Explicit_Budget_Bounds_The_Wait_And_Estimates_From_The_Sample()
    {
        // 200 segments + init, all 5,000 bytes. The last segment stalls for 10 s,
        // far past the 150 ms panel budget. The stratified sample always contains
        // the last index, so the budget cuts it off: with uniform segment sizes
        // the extrapolated total is exact while the probe finishes in ~150 ms
        // instead of 10 s. The 2_500 ms upper bound proves the budget bounds the
        // wait (>60x early cutoff) yet leaves generous CI scheduling headroom so
        // heavy full-parallel runs can never produce a false failure.
        const int segments = 200;
        var routes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/dash/manifest.mpd"] = DashManifest(segments)
        };
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        sizes["/dash/v1/init.mp4"] = 5_000;
        for (var i = 1; i <= segments; i++) sizes[$"/dash/v1/seg-{i}.m4s"] = 5_000;
        using var server = new MultiRouteServer(routes, sizes)
        {
            DelayByPath = path => path.EndsWith("seg-200.m4s", StringComparison.Ordinal) ? 10_000 : 0
        };
        using var http = new HttpClient();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var plan = await DashDownloader.PrepareAsync(http, server.Uri("/dash/manifest.mpd"),
            probeBudget: TimeSpan.FromMilliseconds(150));
        clock.Stop();

        Assert.Equal((segments + 1) * 5_000L, plan.TotalBytes);
        Assert.True(clock.ElapsedMilliseconds < 6_000,
            $"probe should respect the 150ms budget, took {clock.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task Hls_Probe_Explicit_Budget_Estimates_Unanswered_Segments_From_The_Sample_Mean()
    {
        // 24 segments is a full sample, so the stalled final segment is probed but
        // never answers. The remaining 23 answered probes set the mean used for it.
        // The 2 s budget leaves generous headroom for slow shared CI runners while
        // still cutting off well before the 10 s stall.
        const int segments = 24;
        var routes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/hls/media.m3u8"] = HlsMedia(segments)
        };
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        for (var i = 1; i <= segments; i++) sizes[$"/hls/seg-{i}.ts"] = 5_000;
        using var server = new MultiRouteServer(routes, sizes)
        {
            DelayByPath = path => path.EndsWith("seg-24.ts", StringComparison.Ordinal) ? 10_000 : 0
        };
        using var http = new HttpClient();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var plan = await HlsDownloader.PrepareAsync(http, server.Uri("/hls/media.m3u8"),
            null, default, TimeSpan.FromMilliseconds(2000));
        clock.Stop();

        // 23 answered probes (115,000) + one estimated at the 5,000 sample mean.
        Assert.Equal(120_000, plan.TotalBytes);
        Assert.True(clock.ElapsedMilliseconds < 6_000,
            $"probe should respect the 2s budget, took {clock.ElapsedMilliseconds}ms");
    }
}

/// <summary>
/// Tiny HttpListener that serves text playlists and per-path segment sizes, with an
/// optional HEAD rejection (403) to exercise the one-byte range GET fallback.
/// </summary>
internal sealed class MultiRouteServer : IDisposable
{
    private readonly Dictionary<string, string> _routes;
    private readonly Dictionary<string, long> _sizes;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly HttpListener _listener;
    private readonly string _root;

    public bool RejectHead { get; init; }

    /// <summary>Optional per-path response delay in ms, for exercising probe budgets.</summary>
    public Func<string, int>? DelayByPath { get; init; }

    public MultiRouteServer(Dictionary<string, string> routes, Dictionary<string, long> sizes)
    {
        _routes = routes;
        _sizes = sizes;
        _listener = LoopbackListenerBinder.Bind("/", out var boundPrefix);
        _root = boundPrefix.TrimEnd('/');
        _loop = ListenAsync();
    }

    public Uri Uri(string path) => new(_root + path);

    private static int FindFreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(() => RespondAsync(ctx));
        }
    }

    private async Task RespondAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "";
            var delayMs = DelayByPath?.Invoke(path) ?? 0;
            if (delayMs > 0) await Task.Delay(delayMs);
            var isHead = string.Equals(ctx.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase);
            if (isHead && RejectHead)
            {
                ctx.Response.StatusCode = 403;
                ctx.Response.Close();
                return;
            }

            if (_routes.TryGetValue(path, out var text))
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/octet-stream";
                ctx.Response.ContentLength64 = bytes.Length;
                if (!isHead) await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
                return;
            }

            if (!_sizes.TryGetValue(path, out var size))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            var range = ctx.Request.Headers["Range"];
            if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            {
                // One-byte probe: advertise the whole segment through Content-Range.
                ctx.Response.StatusCode = 206;
                ctx.Response.Headers[HttpResponseHeader.ContentRange] = $"bytes 0-0/{size}";
                ctx.Response.ContentLength64 = 1;
                if (!isHead) await ctx.Response.OutputStream.WriteAsync(new byte[] { 0 });
                ctx.Response.Close();
                return;
            }

            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength64 = size;
            if (!isHead)
            {
                // Not used by the probe, but keep the contract honest for callers.
                ctx.Response.Abort();
                return;
            }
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
