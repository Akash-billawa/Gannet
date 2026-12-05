using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Gannet.Core.SiteGrabber;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.SiteGrabber;

internal sealed class RobotsServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private volatile int _status = 200;
    private volatile string _body = "";

    public RobotsServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }
    public Uri Seed => new($"http://127.0.0.1:{Port}/index.html");
    public void Respond(int status, string body) { _status = status; _body = body; }
    public void RespondBytes(int status, byte[] bytes) { _status = status; _body = Encoding.UTF8.GetString(bytes); }

    private async Task ServeAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
            catch { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    {
                        var stream = client.GetStream();
                        var buffer = new byte[4096];
                        var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                        var path = Encoding.ASCII.GetString(buffer, 0, read).Split('\r')[0].Split(' ')[1];
                        var body = path == "/robots.txt" ? Encoding.UTF8.GetBytes(_body) : Array.Empty<byte>();
                        var status = _status;
                        var header = $"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 404 ? "Not Found" : "Error")}\r\n" +
                                     $"Content-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
                        if (body.Length > 0) await stream.WriteAsync(body).ConfigureAwait(false);
                        await stream.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch { }
            });
        }
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class RobotsPolicyTests
{
    [Fact]
    public void GroupPrecedence_GannetOverridesWildcard()
    {
        var rules = RobotsPolicy.Parse("""
            User-agent: *
            Disallow: /

            User-agent: Gannet
            Allow: /public/
            Disallow: /private/
            """);
        Assert.True(rules.FetchedSuccessfully);
        Assert.True(rules.IsAllowed(new Uri("https://example.test/public/a.pdf")));
        Assert.False(rules.IsAllowed(new Uri("https://example.test/private/a.pdf")));
        Assert.True(rules.IsAllowed(new Uri("https://example.test/other"))); // wildcard group ignored
    }

    [Fact]
    public void LongestMatch_TieAllowWins_AndDollarAnchor()
    {
        var rules = RobotsPolicy.Parse("""
            User-agent: *
            Disallow: /files/
            Allow: /files/public/
            Disallow: /secret$
            """);
        Assert.True(rules.IsAllowed(new Uri("https://example.test/files/public/doc.pdf")));
        Assert.False(rules.IsAllowed(new Uri("https://example.test/files/private/doc.pdf")));
        Assert.False(rules.IsAllowed(new Uri("https://example.test/secret")));
        Assert.True(rules.IsAllowed(new Uri("https://example.test/secret/more")));
    }

    [Fact]
    public void CrawlDelay_IsClampedToThirtySeconds()
    {
        var rules = RobotsPolicy.Parse("User-agent: *\nCrawl-delay: 99999\n");
        Assert.Equal(TimeSpan.FromSeconds(30), rules.CrawlDelay);
        Assert.True(rules.IsAllowed(new Uri("https://example.test/a")));
    }

    [Fact]
    public async Task RealLoopback_FetchStatuses_MapToRfc9309Outcomes()
    {
        using var server = new RobotsServer();
        using var client = new HttpClient();
        var policy = new RobotsPolicy(null, client, null,
            new UrlValidationContext(UrlSourceKind.UserTypedDirect));

        server.Respond(200, "User-agent: *\nDisallow: /private/\n");
        var loaded = await policy.FetchAsync(server.Seed);
        Assert.Equal(RobotsFetchOutcome.Loaded, loaded.Outcome);
        Assert.True(loaded.IsAllowed(new Uri(server.Seed, "/public/a.zip")));
        Assert.False(loaded.IsAllowed(new Uri(server.Seed, "/private/a.zip")));

        server.Respond(404, "");
        Assert.Equal(RobotsFetchOutcome.NotFoundAllowAll, (await policy.FetchAsync(server.Seed)).Outcome);

        server.Respond(403, "");
        var denied = await policy.FetchAsync(server.Seed);
        Assert.Equal(RobotsFetchOutcome.UnavailableFailClosed, denied.Outcome);
        Assert.False(denied.IsAllowed(new Uri(server.Seed, "/public/a.zip")));

        server.Respond(500, "");
        Assert.Equal(RobotsFetchOutcome.UnavailableFailClosed, (await policy.FetchAsync(server.Seed)).Outcome);

        server.Respond(200, new string('x', 600 * 1024));
        var oversized = await policy.FetchAsync(server.Seed, 524_288);
        Assert.Equal(RobotsFetchOutcome.UnavailableFailClosed, oversized.Outcome);
    }

    [Fact]
    public void MalformedHtmlTwoMegabytes_ParsesLinearly()
    {
        var text = new string('x', 2 * 1024 * 1024);
        var clock = Stopwatch.StartNew();
        var rules = RobotsPolicy.Parse(text);
        clock.Stop();
        Assert.True(clock.ElapsedMilliseconds < 100, $"took {clock.ElapsedMilliseconds} ms");
        Assert.True(rules.IsAllowed(new Uri("https://example.test/a")));
    }
}
