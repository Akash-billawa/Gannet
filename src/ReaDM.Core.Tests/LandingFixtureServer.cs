using System.Net;
using System.Text;

namespace ReaDM.Core.Tests;

// Deterministic loopback fixture for the download resolver. Reproduces the
// shape of an HTML download landing page (text/html, ~87 KB body, meta
// refresh + anchor to a large "ISO") without touching the network.
public sealed class LandingFixtureServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly long _isoLength;
    private readonly bool _headSupported;
    private readonly bool _contentLengthSent;
    private readonly string? _contentDisposition;
    private readonly string? _overrideIsoHref;
    private readonly byte[] _fixtureTorrent = BuildSingleFileTorrent(
        "ubuntu-26.04.1-desktop-amd64.iso", 6_482_409_472L);

    public HttpListener Listener { get; }
    public Uri BaseUrl { get; }
    public Uri LandingUrl { get; }
    public Uri RedirectUrl { get; }
    public Uri LoopAUrl { get; }
    public Uri LoopBUrl { get; }
    public Uri IsoUrl { get; }
    public Uri MetaLandingUrl { get; }
    public Uri MultiLandingUrl { get; }
    public Uri BrokenLandingUrl { get; }
    public Uri JsOnlyUrl { get; }
    public Uri LoginUrl { get; }
    public Uri TorrentUrl { get; }

    // The ISO payload never travels the wire: metadata tests probe headers,
    // and a full download is exercised only against a tiny file.
    public LandingFixtureServer(long isoLength = 6_482_409_472L,
        bool headSupported = true,
        bool contentLengthSent = true,
        string? contentDisposition = null,
        string? overrideIsoHref = null)
    {
        _isoLength = isoLength;
        _headSupported = headSupported;
        _contentLengthSent = contentLengthSent;
        _contentDisposition = contentDisposition;
        _overrideIsoHref = overrideIsoHref;

        var port = FindFreePort();
        BaseUrl = new Uri($"http://127.0.0.1:{port}/");
        var prefix = BaseUrl.ToString();
        LandingUrl = new Uri(prefix + "thank-you?architecture=amd64&lts=true&version=26.04.1");
        RedirectUrl = new Uri(prefix + "redirect-to-landing");
        LoopAUrl = new Uri(prefix + "loop/a");
        LoopBUrl = new Uri(prefix + "loop/b");
        IsoUrl = new Uri(prefix + "releases/ubuntu-26.04.1-desktop-amd64.iso");
        MetaLandingUrl = new Uri(prefix + "meta-landing");
        MultiLandingUrl = new Uri(prefix + "multi-landing");
        BrokenLandingUrl = new Uri(prefix + "broken-landing");
        JsOnlyUrl = new Uri(prefix + "js-only");
        LoginUrl = new Uri(prefix + "login");
        TorrentUrl = new Uri(prefix + "fixture.torrent");

        Listener = new HttpListener();
        Listener.Prefixes.Add(prefix);
        Listener.Start();
        _loop = ListenerLoopAsync();
    }

    private static byte[] BuildSingleFileTorrent(string name, long length)
    {
        // Bencode the minimal single-file torrent manually: it is short, it is
        // deterministic, and it avoids an extra dependency just for this fixture.
        var announce = "http://127.0.0.1:1/announce";
        var info =
            $"d6:lengthi{length}e4:name{name.Length}:{name}e";
        var torrent =
            $"d8:announce{announce.Length}:{announce}4:info{info}e";
        return System.Text.Encoding.ASCII.GetBytes(torrent);
    }

    private static int FindFreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }

    private async Task ListenerLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await Listener.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or OperationCanceledException) { return; }
            catch (Exception) { return; }
            _ = Task.Run(() => { WriteResponseAsync(ctx); }, _cts.Token);
        }
    }

    private void WriteResponseAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url!.AbsolutePath;
            var method = ctx.Request.HttpMethod;
            var isHead = method == "HEAD";

            if (!_headSupported && isHead)
            {
                ctx.Response.StatusCode = 405;
                ctx.Response.Close();
                return;
            }

            if (path == "/redirect-to-landing")
            {
                ctx.Response.Redirect(LandingUrl.ToString());
                ctx.Response.Close();
                return;
            }
            if (path == "/loop/a") { ctx.Response.Redirect(LoopBUrl.ToString()); ctx.Response.Close(); return; }
            if (path == "/loop/b") { ctx.Response.Redirect(LoopAUrl.ToString()); ctx.Response.Close(); return; }

            if (path == "/fixture.torrent")
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/x-bittorrent";
                ctx.Response.ContentLength64 = _fixtureTorrent.Length;
                ctx.Response.Headers[HttpResponseHeader.AcceptRanges] = "bytes";
                if (isHead) { ctx.Response.Close(); return; }
                ctx.Response.OutputStream.Write(_fixtureTorrent, 0, _fixtureTorrent.Length);
                ctx.Response.OutputStream.Close();
                return;
            }

            if (path is "/releases/ubuntu-26.04.1-desktop-amd64.iso"
                or "/releases/ubuntu-26.04.1-desktop-arm64.iso")
            {
                WriteIso(ctx, isHead);
                return;
            }

            var isoHref = _overrideIsoHref ?? "/releases/ubuntu-26.04.1-desktop-amd64.iso";
            var html = path switch
            {
                "/thank-you" => LandingPage(isoHref: isoHref),
                "/meta-landing" => LandingPage(isoHref: "/releases/ubuntu-26.04.1-desktop-amd64.iso", anchor: false),
                "/multi-landing" => MultiCandidatePage(),
                "/broken-landing" => LandingPage(isoHref: "/releases/missing.iso"),
                "/js-only" => JsOnlyPage(),
                "/login" => LoginPage(),
                _ => null
            };
            if (html is not null)
            {
                WriteHtml(ctx, html, isHead);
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

    private void WriteIso(HttpListenerContext ctx, bool isHead)
    {
        var range = ParseRange(ctx.Request.Headers["Range"]);
        var partial = range is not null && _contentLengthSent;
        var start = partial ? range!.Value.start : 0;
        var length = partial ? range!.Value.length : (isHead ? _isoLength : Math.Min(_isoLength, 4096));
        // HEAD and 206 responses describe the full file but only a tiny
        // body is ever written. A full GET (no Range) writes the small
        // prefix and advertises the deterministic length.
        if (!_contentLengthSent)
        {
            ctx.Response.SendChunked = true;
        }
        ctx.Response.StatusCode = partial ? 206 : 200;
        ctx.Response.Headers[HttpResponseHeader.ContentType] = "application/x-iso9660-image";
        if (_contentLengthSent) ctx.Response.ContentLength64 = isHead ? _isoLength : (partial ? length : Math.Min(_isoLength, 4096));
        ctx.Response.Headers[HttpResponseHeader.AcceptRanges] = "bytes";
        if (!string.IsNullOrEmpty(_contentDisposition))
            ctx.Response.Headers["Content-Disposition"] = _contentDisposition;
        if (partial)
            ctx.Response.Headers[HttpResponseHeader.ContentRange] = $"bytes {start}-{start + length - 1}/{_isoLength}";
        if (isHead) { ctx.Response.Close(); return; }
        var buf = Encoding.ASCII.GetBytes(new string('A', (int)Math.Min(length, 4096)));
        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
        ctx.Response.OutputStream.Close();
    }

    private static (long start, long length)? ParseRange(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(header, @"^bytes\s*=\s*(\d+)\s*-\s*(\d*)\s*$");
        if (!m.Success) return null;
        var start = long.Parse(m.Groups[1].Value);
        var end = string.IsNullOrEmpty(m.Groups[2].Value) ? start : long.Parse(m.Groups[2].Value);
        return (start, end - start + 1);
    }

    private void WriteHtml(HttpListenerContext ctx, string html, bool isHead)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.Headers[HttpResponseHeader.ContentType] = "text/html; charset=utf-8";
        if (isHead) { ctx.Response.Close(); return; }
        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        ctx.Response.OutputStream.Close();
    }

    // ~87 KB thank-you page: a large inline script blob plus padding comment
    // pushes the body to the observed landing-page size class, with a
    // noscript meta refresh and a plain anchor — no script-executed URL.
    private string LandingPage(string isoHref, bool anchor = true)
    {
        var head = new StringBuilder();
        head.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Thank you for downloading</title>");
        head.Append("<noscript><meta http-equiv=\"refresh\" content=\"3;url=").Append(isoHref).Append("\" /></noscript>");
        head.Append("</head><body><main>");
        head.Append("<h1>Thank you!</h1><p>Your download will start shortly.</p>");
        if (anchor)
            head.Append("<p><a href=\"").Append(isoHref).Append("\">download now</a></p>");
        head.Append("<p>Need a different edition? <a href=\"https://example.invalid/docs\">Compare editions</a> (");
        head.Append(new string('x', 2000)).Append(").</p>");
        head.Append("</main><script>").Append(new string('y', 60000)).Append("</script>");
        head.Append("<!--").Append(new string('z', 24000)).Append("--></body></html>");
        return head.ToString();
    }

    private string MultiCandidatePage()
    {
        var head = new StringBuilder();
        head.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Choose your download</title></head><body><main>");
        head.Append("<h1>Choose a download</h1>");
        head.Append("<a href=\"/releases/ubuntu-26.04.1-desktop-amd64.iso\">Download 64-bit desktop (AMD64)</a>");
        head.Append("<a href=\"/releases/ubuntu-26.04.1-desktop-arm64.iso\">Download 64-bit desktop (ARM64)</a>");
        head.Append("</main></body></html>");
        return head.ToString();
    }

    private string JsOnlyPage() =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Loading…</title></head><body><div id=\"app\"></div>" +
        "<script>window.__download = '/releases/ubuntu-26.04.1-desktop-amd64.iso';</script></body></html>";

    private string LoginPage() =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Sign in</title></head><body><form>" +
        "<input type=\"text\" name=\"user\"><input type=\"password\" name=\"pass\"><button>Sign in</button></form></body></html>";

    public void Dispose()
    {
        _cts.Cancel();
        try { Listener.Stop(); } catch { }
        try { _loop.Wait(1000); } catch { }
    }
}
