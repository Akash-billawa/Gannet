using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.SiteGrabber;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.SiteGrabber;

internal sealed class SiteServer : IDisposable
{
    private sealed record Response(int Status, string Type, byte[] Body, string? Location);
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private readonly ConcurrentDictionary<string, Response> _routes = new();

    public SiteServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }
    public Uri Url(string path) => new($"http://127.0.0.1:{Port}{path}");
    public void Add(string path, string contentType, byte[] body, string? location = null, int status = 200)
        => _routes[path] = new Response(status, contentType, body, location);
    public void AddHtml(string path, string html) => Add(path, "text/html", Encoding.UTF8.GetBytes(html));
    public int RequestCount;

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
                        var buffer = new byte[8192];
                        var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                        var parts = Encoding.ASCII.GetString(buffer, 0, read).Split('\r')[0].Split(' ');
                        var path = parts.Length > 1 ? parts[1] : "/";
                        Interlocked.Increment(ref RequestCount);
                        if (!_routes.TryGetValue(path, out var response))
                            response = new Response(404, "text/plain", Array.Empty<byte>(), null);
                        var header = $"HTTP/1.1 {response.Status} {(response.Status == 200 ? "OK" : response.Status == 302 ? "Found" : "Error")}\r\n" +
                                     $"Content-Type: {response.Type}\r\nContent-Length: {response.Body.Length}\r\n" +
                                     (response.Location is null ? "" : $"Location: {response.Location}\r\n") +
                                     "Connection: close\r\n\r\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
                        if (response.Body.Length > 0) await stream.WriteAsync(response.Body).ConfigureAwait(false);
                        await stream.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch { }
            });
        }
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class SiteGrabberEngineIntegrationTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp53-site-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static SiteGrabberEngine NewEngine(string root, HttpClient client, FakeTimeProvider clock)
        => new(new HybridDownloadRouter(new UrlGuard(), new RedirectPolicy(),
                new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(new PersistenceOptions { DataRootPath = NewRoot() }),
                new MotwWriter(), new HostThrottleRegistry()),
            root, client, clock, new UrlValidationContext(UrlSourceKind.UserTypedDirect),
            null, null, null, null);

    private static SiteServer BuildSite(out byte[] pdf1, out byte[] pdf2)
    {
        var server = new SiteServer();
        server.AddHtml("/robots.txt", "User-agent: *\nDisallow: /private/\nAllow: /public/\n");
        server.AddHtml("/index.html", """
            <html><body>
            <a href="/docs/page1.html">docs</a>
            <a href="/private/secret.zip">secret</a>
            <a href="http://other-domain.invalid/out.zip">external</a>
            <a href="http://169.254.169.254/latest">metadata</a>
            <a href="/redirect-offsite">offsite</a>
            <a href="/index.html">cycle</a>
            </body></html>
            """);
        server.AddHtml("/docs/page1.html", """
            <html><body>
            <a href="/docs/sub/page2.html">sub</a>
            <a href="/files/doc1.pdf">one</a>
            <a href="/files/doc2.pdf">two</a>
            </body></html>
            """);
        server.AddHtml("/docs/sub/page2.html", "<html><body><a href=\"/deep/doc3.pdf\">three</a></body></html>");
        server.Add("/redirect-offsite.zip", "application/zip", Array.Empty<byte>(), "http://169.254.169.254/latest", 302);
        pdf1 = RandomNumberGenerator.GetBytes(4096);
        pdf2 = RandomNumberGenerator.GetBytes(2048);
        server.Add("/files/doc1.pdf", "application/pdf", pdf1);
        server.Add("/files/doc2.pdf", "application/pdf", pdf2);
        server.Add("/private/secret.zip", "application/zip", new byte[] { 9 });
        return server;
    }

    [Fact]
    public async Task Discovery_BoundsSafetyAndCycleImmunity()
    {
        using var server = BuildSite(out _, out _);
        var root = NewRoot();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            var engine = NewEngine(root, client, new FakeTimeProvider());
            var events = 0;
            var plan = await engine.DiscoverAsync(server.Url("/index.html"),
                new GrabberScopeOptions(MaxDepth: 1, MaxFiles: 10),
                new GrabberFilterOptions(new[] { ".pdf", ".zip" }),
                new Progress<GrabberDiscoveryProgress>(_ => events++));

            var discovered = plan.Items.Select(i => i.Uri.AbsolutePath).OrderBy(p => p).ToArray();
            Assert.True(discovered.SequenceEqual(new[] { "/files/doc1.pdf", "/files/doc2.pdf" }),
                $"outcome={plan.RobotsOutcome} skipped={plan.SkippedSummary} paths={string.Join(",", discovered)}");
            Assert.True(plan.SkippedSummary.SkippedByRobots >= 1);
            Assert.True(plan.SkippedSummary.SkippedOutOfDomain >= 1);
            Assert.True(plan.SkippedSummary.SkippedBySsrfOrScheme >= 1);
            Assert.True(events >= 2);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task HardCaps_MaxFilesAndMaxDepthClamped()
    {
        using var server = new SiteServer();
        server.AddHtml("/robots.txt", "");
        var links = string.Concat(Enumerable.Range(0, 25).Select(i => $"<a href=\"/files/{i}.pdf\">f</a>"));
        server.AddHtml("/index.html", "<html><body>" + links + "</body></html>");
        var root = NewRoot();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            var engine = NewEngine(root, client, new FakeTimeProvider());
            var scope = new GrabberScopeOptions(MaxDepth: 99, MaxFiles: 5).Normalize();
            Assert.Equal(5, scope.MaxDepth);
            Assert.Equal(5, scope.MaxFiles);
            var plan = await engine.DiscoverAsync(server.Url("/index.html"), scope,
                new GrabberFilterOptions(new[] { ".pdf" }));
            Assert.Equal(5, plan.Items.Count);
            Assert.True(plan.TruncatedByCap);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ExecutePlan_RoutesEveryFileWithExactHashAndMotw()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = BuildSite(out var pdf1, out var pdf2);
        var root = NewRoot();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            var engine = NewEngine(root, client, new FakeTimeProvider());
            var plan = await engine.DiscoverAsync(server.Url("/index.html"),
                new GrabberScopeOptions(MaxDepth: 1, MaxFiles: 10),
                new GrabberFilterOptions(new[] { ".pdf", ".zip" }));
            Assert.Equal(2, plan.Items.Count);

            var result = await engine.ExecutePlanAsync(plan, new GrabberExecutionOptions(MaxConcurrentDownloads: 2));
            Assert.True(result.IsSuccess, result.Reason);
            Assert.Equal(2, result.Outcomes.Count(o => o.Kind == GrabberFileOutcomeKind.Completed));
            Assert.Equal(pdf1, await File.ReadAllBytesAsync(Path.Combine(root, "files", "doc1.pdf")));
            Assert.Equal(pdf2, await File.ReadAllBytesAsync(Path.Combine(root, "files", "doc2.pdf")));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(Path.Combine(root, "files", "doc1.pdf")));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(Path.Combine(root, "files", "doc2.pdf")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task JunctionDestination_IsRejectedAndCancellationStopsCleanly()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = BuildSite(out _, out _);
        var root = NewRoot();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            var engine = NewEngine(root, client, new FakeTimeProvider());
            var plan = await engine.DiscoverAsync(server.Url("/index.html"),
                new GrabberScopeOptions(MaxDepth: 1, MaxFiles: 10),
                new GrabberFilterOptions(new[] { ".pdf" }));
            var item = plan.Items[0];
            var planted = Path.Combine(root, "files");
            var target = Path.Combine(root, "outside");
            Directory.CreateDirectory(target);
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(planted); psi.ArgumentList.Add(target);
            using var process = System.Diagnostics.Process.Start(psi)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);

            var result = await engine.ExecutePlanAsync(plan with { Items = new[] { item } },
                new GrabberExecutionOptions());
            Assert.Equal(GrabberFileOutcomeKind.Failed, Assert.Single(result.Outcomes).Kind);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                engine.ExecutePlanAsync(plan, new GrabberExecutionOptions(), ct: cts.Token));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
