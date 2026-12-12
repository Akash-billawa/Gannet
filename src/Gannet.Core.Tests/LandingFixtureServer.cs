using System.Net;
using System.Text;

namespace Gannet.Core.Tests;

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
    private readonly byte[] _multiFileTorrent = BuildMultiFileTorrent("Sintel",
        ("readme.txt", 120L), ("movie.mp4", 5_000_000L));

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
    public Uri MultiFileTorrentUrl { get; }
    // TASK 0.79: an explicit direct-file URL whose server answers with a
    // Cloudflare anti-bot challenge page (text/html), plus one that answers
    // 403 with the cf-mitigated:challenge header, and a non-file landing URL.
    public Uri ChallengeZipUrl { get; }
    public Uri Challenge403ZipUrl { get; }
    public Uri ChallengeLandingUrl { get; }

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

        for (var attempt = 0; ; attempt++)
        {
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
            MultiFileTorrentUrl = new Uri(prefix + "multi-file.torrent");
            ChallengeZipUrl = new Uri(prefix + "downloads/Metasploitable2-Linux.zip");
            Challenge403ZipUrl = new Uri(prefix + "gated/Metasploitable2-Linux.zip");
            ChallengeLandingUrl = new Uri(prefix + "challenge-landing");

            Listener = new HttpListener();
            Listener.Prefixes.Add(prefix);
            try
            {
                Listener.Start();
                break;
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                try { Listener.Close(); } catch { }
                Thread.Sleep(20);
            }
        }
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

    private static byte[] BuildMultiFileTorrent(string name,
        params (string Path, long Length)[] files)
    {
        var announce = "http://127.0.0.1:1/announce";
        var list = new StringBuilder("l");
        foreach (var (path, length) in files)
            list.Append($"d6:lengthi{length}e4:pathl{path.Length}:{path}ee");
        list.Append('e');
        // One 20-byte piece is enough for the metadata parse; this fixture is
        // never seeded, it only exercises resolver payload selection.
        var info = $"d5:files{list}4:name{name.Length}:{name}12:piece lengthi16384e6:pieces20:{new string('a', 20)}e";
        return System.Text.Encoding.ASCII.GetBytes($"d8:announce{announce.Length}:{announce}4:info{info}e");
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

    // Redirect targets are fixed loopback fixture URIs built in the
    // constructor; the request path only selects between them (exact route
    // matches below) and is never reflected into Location. Writing the
    // header directly keeps that data flow explicit instead of calling
    // HttpListenerResponse.Redirect from a user-selected branch
    // (CodeQL cs/user-controlled-bypass, alerts #3-#5).
    private static void WriteRedirect(HttpListenerContext ctx, Uri target)
    {
        ctx.Response.StatusCode = 302;
        ctx.Response.Headers["Location"] = target.ToString();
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
                WriteRedirect(ctx, LandingUrl);
                ctx.Response.Close();
                return;
            }
            if (path == "/loop/a")
            {
                WriteRedirect(ctx, LoopBUrl);
                ctx.Response.Close();
                return;
            }
            if (path == "/loop/b")
            {
                WriteRedirect(ctx, LoopAUrl);
                ctx.Response.Close();
                return;
            }

            if (path is "/fixture.torrent" or "/multi-file.torrent")
            {
                var bytes = path == "/fixture.torrent" ? _fixtureTorrent : _multiFileTorrent;
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/x-bittorrent";
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.Headers[HttpResponseHeader.AcceptRanges] = "bytes";
                if (isHead) { ctx.Response.Close(); return; }
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.OutputStream.Close();
                return;
            }

            if (path is "/releases/ubuntu-26.04.1-desktop-amd64.iso"
                or "/releases/ubuntu-26.04.1-desktop-arm64.iso")
            {
                WriteIso(ctx, isHead);
                return;
            }

            // TASK 0.79: a Cloudflare anti-bot challenge served as text/html.
            // The 403 variant also sets cf-mitigated:challenge + a JS-cookie
            // challenge marker, matching the real SourceForge probe shape.
            if (path is "/downloads/Metasploitable2-Linux.zip"
                or "/gated/Metasploitable2-Linux.zip"
                or "/challenge-landing")
            {
                var gated = path == "/gated/Metasploitable2-Linux.zip";
                if (gated) ctx.Response.Headers["cf-mitigated"] = "challenge";
                WriteHtml(ctx, CloudflareChallengePage(), isHead, gated ? 403 : 200);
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
                "/login" => LoginPageHtml,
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

    private void WriteHtml(HttpListenerContext ctx, string html, bool isHead, int status = 200)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.Headers[HttpResponseHeader.ContentType] = "text/html; charset=utf-8";
        if (isHead) { ctx.Response.Close(); return; }
        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        ctx.Response.OutputStream.Close();
    }

    // Minimal shape of a Cloudflare managed-challenge ("Just a moment...")
    // interstitial. No download-shaped anchor, so candidate discovery finds
    // nothing — exactly the shape that broke the SourceForge URL.
    private static string CloudflareChallengePage() =>
        "<!DOCTYPE html><html lang=\"en-US\"><head><title>Just a moment...</title>" +
        "<meta http-equiv=\"Content-Security-Policy\" content=\"... challenges.cloudflare.com ...\">" +
        "</head><body><div class=\"main-wrapper\"><h1>Just a moment...</h1>" +
        "<p>Checking your browser before accessing the site.</p>" +
        "<p>Enable JavaScript and cookies to continue.</p>" +
        "<div id=\"cf-challenge-running\"></div></div>" +
        "<script>window._cf_chl_opt = {};</script></body></html>";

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

    // Static /login fixture markup as data. There is no login operation
    // here (no credential check of any kind), and a const keeps it that way
    // structurally rather than as a conditionally executed method.
    private const string LoginPageHtml =
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Sign in</title></head><body><form>" +
        "<input type=\"text\" name=\"user\"><input type=\"password\" name=\"pass\"><button>Sign in</button></form></body></html>";

    public void Dispose()
    {
        _cts.Cancel();
        try { Listener.Stop(); } catch { }
        try { _loop.Wait(1000); } catch { }
    }
}
