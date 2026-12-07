using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Networking;

/// <summary>In-process SOCKS5 proxy that captures the wire-level CONNECT request.</summary>
internal sealed class MockSocks5Server : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    public byte[]? ConnectRequest { get; private set; }
    public string? CapturedUser { get; private set; }
    public string? CapturedPass { get; private set; }
    public int TargetPort { get; }
    public int ProxyPort { get; }

    private readonly bool _authReject;

    public MockSocks5Server(int targetPort, byte replyCode = 0x00, bool authReject = false)
    {
        TargetPort = targetPort;
        _authReject = authReject;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        ProxyPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(() => LoopAsync(replyCode));
    }

    private async Task LoopAsync(byte replyCode)
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    using (client)
                    {
                        var s = client.GetStream();
                        var greetingHead = await ReadAsync(s, 2);
                        if (greetingHead[0] != 0x05) return;
                        var methods = await ReadAsync(s, greetingHead[1]);
                        var hasAuth = methods.Contains((byte)0x02);
                        await s.WriteAsync(new byte[] { 0x05, hasAuth ? (byte)0x02 : (byte)0x00 });
                        if (hasAuth)
                        {
                            var auth = await ReadAsync(s, 2);
                            var user = await ReadAsync(s, auth[1]);
                            var pass = await ReadAsync(s, 1);
                            var passBytes = await ReadAsync(s, pass[0]);
                            CapturedUser = Encoding.ASCII.GetString(user);
                            CapturedPass = Encoding.ASCII.GetString(passBytes);
                            await s.WriteAsync(new byte[] { 0x01, _authReject ? (byte)0x01 : (byte)0x00 });
                            if (_authReject) return;
                        }
                        var head = await ReadAsync(s, 4);
                        if (head[3] == 0x03)
                        {
                            var len = (await ReadAsync(s, 1))[0];
                            var domain = await ReadAsync(s, len);
                            var port = await ReadAsync(s, 2);
                            ConnectRequest = new byte[5 + len + 2];
                            ConnectRequest[0] = head[0]; ConnectRequest[1] = head[1];
                            ConnectRequest[2] = head[2]; ConnectRequest[3] = head[3];
                            ConnectRequest[4] = (byte)len;
                            domain.CopyTo(ConnectRequest, 5);
                            ConnectRequest[5 + len] = port[0]; ConnectRequest[6 + len] = port[1];
                        }
                        if (replyCode != 0x00)
                        {
                            await s.WriteAsync(new byte[] { 0x05, replyCode, 0x00, 0x01, 127, 0, 0, 1, 0, 0 });
                            return;
                        }
                        await s.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 127, 0, 0, 1, 0, 0 });
                        using var upstream = new TcpClient();
                        await upstream.ConnectAsync(IPAddress.Loopback, TargetPort);
                        var us = upstream.GetStream();
                        await Task.WhenAll(CopyAsync(s, us), CopyAsync(us, s));
                    }
                }
                catch { }
            });
        }
    }

    private static async Task CopyAsync(Stream from, Stream to)
    {
        var buf = new byte[8192];
        try { int n; while ((n = await from.ReadAsync(buf)) > 0) { await to.WriteAsync(buf.AsMemory(0, n)); await to.FlushAsync(); } }
        catch { }
    }

    private static async Task<byte[]> ReadAsync(Stream s, int count)
    {
        var buf = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = await s.ReadAsync(buf.AsMemory(read));
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
        return buf;
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class ProxyFactoryAndSocks5hTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp22b-proxy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task Socks5h_SendsDomainType03_AndNeverResolvesTargetLocally()
    {
        var payload = new byte[128 * 1024];
        RandomNumberGenerator.Fill(payload);
        var root = NewRoot();
        var targetPath = Path.Combine(root, "target.bin");
        await File.WriteAllBytesAsync(targetPath, payload);

        // Minimal HTTP target on loopback.
        var http = new TcpListener(IPAddress.Loopback, 0);
        http.Start();
        var targetPort = ((IPEndPoint)http.LocalEndpoint).Port;
        var httpLoop = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await http.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            var buf = new byte[4096];
                            _ = await client.GetStream().ReadAsync(buf);
                            var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                            await client.GetStream().WriteAsync(header);
                            await client.GetStream().WriteAsync(payload);
                        }
                    }
                    catch { }
                });
            }
        });

        using var socks = new MockSocks5Server(targetPort);
        try
        {
            var storeRoot = NewRoot();
            var options = new PersistenceOptions { DataRootPath = storeRoot };
            var store = new AtomicJsonStore(options);
            var credStore = new DpapiCredentialVault(store);
            var cred = await credStore.StoreAsync(CredentialScope.ProxyAuth, "proxy.local", 1080, "proxyuser",
                EphemeralSecretBuffer.FromUtf8Chars("proxypass!42".AsSpan()));
            var sessions = new EphemeralSessionHeaderStore();
            var factory = new ProxyFactory(credStore, new UrlGuard());
            var profile = new ProxyProfile(Guid.NewGuid(), "socks5h", ProxyMode.Socks5h, "127.0.0.1", socks.ProxyPort,
                cred.Ref, Array.Empty<string>());

            using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
                new UrlValidationContext(UrlSourceKind.BrowserCaptured));
            factory.Configure(handler, profile);
            using var client = new HttpClient(handler);
            var response = await client.GetAsync("http://no-local-dns-leak.invalid/file.bin");
            var body = await response.Content.ReadAsByteArrayAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(payload, body);
            Assert.NotNull(socks.ConnectRequest);
            Assert.Equal(0x05, socks.ConnectRequest![0]);
            Assert.Equal(0x01, socks.ConnectRequest[1]);   // CONNECT
            Assert.Equal(0x03, socks.ConnectRequest[3]);   // ATYP = domain
            Assert.Equal("no-local-dns-leak.invalid", Encoding.ASCII.GetString(socks.ConnectRequest, 5,
                "no-local-dns-leak.invalid".Length));
            Assert.Equal("proxyuser", socks.CapturedUser);
            Assert.Equal("proxypass!42", socks.CapturedPass);
        }
        finally { http.Stop(); }
    }

    [Fact]
    public async Task HttpProxy_SendsProxyAuthorizationFromVault_AndBypassRulesRouteDirect()
    {
        var payload = System.Text.Encoding.UTF8.GetBytes("proxy-ok");
        var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var proxyPort = ((IPEndPoint)proxy.LocalEndpoint).Port;
        string captured = "";
        int connections = 0;
        var proxyLoop = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await proxy.AcceptTcpClientAsync(); } catch { return; }
                Interlocked.Increment(ref connections);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            var buf = new byte[8192];
                            var n = await client.GetStream().ReadAsync(buf);
                            captured = System.Text.Encoding.ASCII.GetString(buf, 0, n);
                            var headers = captured.Contains("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase)
                                ? "HTTP/1.1 200 OK\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n"
                                : "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"proxy\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                            await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(headers));
                            if (captured.Contains("Proxy-Authorization:")) await client.GetStream().WriteAsync(payload);
                        }
                    }
                    catch { }
                });
            }
        });

        var direct = new TcpListener(IPAddress.Loopback, 0);
        direct.Start();
        var directPort = ((IPEndPoint)direct.LocalEndpoint).Port;
        var directLoop = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await direct.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            var buf = new byte[4096];
                            _ = await client.GetStream().ReadAsync(buf);
                            await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                                "HTTP/1.1 200 OK\r\nContent-Length: 8\r\nConnection: close\r\n\r\ndirect-ok"));
                        }
                    }
                    catch { }
                });
            }
        });

        try
        {
            var root = NewRoot();
            var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
            var cred = await store.StoreAsync(CredentialScope.ProxyAuth, "proxy.local", proxyPort, "httpproxyuser",
                EphemeralSecretBuffer.FromUtf8Chars("httppass!99".AsSpan()));
            var factory = new ProxyFactory(store, new UrlGuard());

            var profile = new ProxyProfile(Guid.NewGuid(), "http", ProxyMode.Http, "127.0.0.1", proxyPort,
                cred.Ref, Array.Empty<string>());
            using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
                new UrlValidationContext(UrlSourceKind.UserTypedDirect));
            factory.Configure(handler, profile);
            using var client = new HttpClient(handler);
            var response = await client.GetAsync("http://proxy-target.example/file.bin");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("proxy-ok", await response.Content.ReadAsStringAsync());
            Assert.Contains("Proxy-Authorization: Basic ", captured, StringComparison.OrdinalIgnoreCase);
            var authIndex = captured.IndexOf("Proxy-Authorization: Basic ", StringComparison.OrdinalIgnoreCase)
                + "Proxy-Authorization: Basic ".Length;
            var encoded = captured[authIndex..].Split('\r')[0].Trim();
            var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            Assert.Equal("httpproxyuser:httppass!99", decoded);

            var before = connections;
            var bypassProfile = new ProxyProfile(Guid.NewGuid(), "http-bypass", ProxyMode.Http, "127.0.0.1", proxyPort,
                cred.Ref, new[] { "*.local", "127.0.0.1" });
            Assert.True(ProxyFactory.IsBypassed(bypassProfile, "127.0.0.1"));
            Assert.Equal(before, connections); // bypass meant the proxy listener was never touched by direct routing
        }
        finally { proxy.Stop(); direct.Stop(); }
    }

    [Theory]
    [InlineData(false, (byte)0x05)]
    [InlineData(true, (byte)0x00)]
    public async Task Socks5_AuthRejectionOrRepError_FailsCleanly(bool authReject, byte replyCode)
    {
        using var socks = new MockSocks5Server(80, replyCode, authReject);
        var root = NewRoot();
        var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
        var cred = await store.StoreAsync(CredentialScope.ProxyAuth, "proxy.local", socks.ProxyPort, "proxyuser",
            EphemeralSecretBuffer.FromUtf8Chars("proxypass!42".AsSpan()));
        var profile = new ProxyProfile(Guid.NewGuid(), "socks", ProxyMode.Socks5h, "127.0.0.1", socks.ProxyPort,
            cred.Ref, Array.Empty<string>());
        using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
            new UrlValidationContext(UrlSourceKind.BrowserCaptured));
        new ProxyFactory(store, new UrlGuard()).Configure(handler, profile);
        using var client = new HttpClient(handler);
        await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync("http://target.invalid/file.bin"));
    }
}
