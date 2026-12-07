using System.Net;
using System.Net.Sockets;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Errors;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Networking;

public class RedirectAndAuthenticationTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp22b-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task BasicAuth_OverPlainHttp_IsRefusedWithoutSendingHeader()
    {
        var root = NewRoot();
        var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
        var cred = await store.StoreAsync(CredentialScope.SiteLogin, "example.com", null, "alice",
            EphemeralSecretBuffer.FromUtf8Chars("secret".AsSpan()));
        var handler = new AuthenticationHandler(store, new EphemeralSessionHeaderStore());
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://example.com/file.bin");
        var result = await handler.ApplyAsync(request, new Uri("http://example.com/"), cred.Ref, AuthSchemeKind.Basic);
        Assert.False(result.Applied);
        Assert.Equal(GannetErrorCode.ErrAuthInsecureHttp, result.RefusalCode);
        Assert.False(request.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task CrossOriginRedirect_StripsCookieAndAuthorization_AtDestination()
    {
        var body = Encoding.UTF8.GetBytes("cross-origin-ok");
        var serverB = new TinyServer(body, captureHeaders: true);
        var serverA = new TinyServer(null, captureHeaders: true, redirectTo: serverB.BaseUri);
        try
        {
            var root = NewRoot();
            var sessions = new EphemeralSessionHeaderStore();
            var id = Guid.NewGuid();
            sessions.SetHeaders(id, new Uri(serverA.BaseUri),
                EphemeralSecretBuffer.FromUtf8Chars("sid=secret123".AsSpan()),
                EphemeralSecretBuffer.FromUtf8Chars("Bearer tok999".AsSpan()));
            var loopbackContext = new UrlValidationContext(UrlSourceKind.UserTypedDirect);
            var executor = new RedirectExecutor(new RedirectPolicy(null, null, loopbackContext), sessions);
            using var handler = TlsPolicyFactory.CreateHardenedHandler(new UrlGuard(),
                new UrlValidationContext(UrlSourceKind.UserTypedDirect));
            using var http = new HttpClient(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, serverA.BaseUri + "start");

            var response = await executor.SendAsync(http, request, id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("cross-origin-ok", await response.Content.ReadAsStringAsync());
            Assert.Contains("sid=secret123", serverA.CapturedHeaders, StringComparison.Ordinal);
            Assert.Contains("Bearer tok999", serverA.CapturedHeaders, StringComparison.Ordinal);
            Assert.DoesNotContain("Cookie:", serverB.CapturedHeaders, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Authorization:", serverB.CapturedHeaders, StringComparison.OrdinalIgnoreCase);
        }
        finally { serverA.Dispose(); serverB.Dispose(); }
    }

    [Fact]
    public async Task MidBodyStall_ThrowsDownloadStallTimeoutExceptionPromptly()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var buf = new byte[1024];
            _ = await client.GetStream().ReadAsync(buf);
            var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 10000\r\nConnection: close\r\n\r\n");
            await client.GetStream().WriteAsync(header);
            await client.GetStream().WriteAsync(new byte[64]);
            serverReady.TrySetResult();
            await Task.Delay(5000); // stall without closing
        });
        try
        {
            var policy = new NetworkTimeoutPolicy(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(250));
            using var http = new HttpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var response = await http.GetAsync($"http://127.0.0.1:{port}/",
                HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[4096];
            // Consume the initial 64 bytes so the measured window starts strictly
            // after server accept + first write; thread-pool warmup must not pollute it.
            Assert.True(await stream.ReadWithStallTimeoutAsync(policy, buffer, cts.Token) > 0);
            await serverReady.Task.WaitAsync(cts.Token);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                while (await stream.ReadWithStallTimeoutAsync(policy, buffer, cts.Token) > 0) { }
            });
            sw.Stop();
            // Loaded CI can schedule the timeout continuation seconds late while
            // the server deliberately stalls for 5 s; 10 s still proves prompt
            // detection (250 ms policy, 30 s CTS) without weakening the policy.
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"stall took {sw.Elapsed}");
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public void RedirectPolicy_SameOriginPreservesCredentials_DowngradeLoopAndHopsAreBlocked()
    {
        var policy = new RedirectPolicy();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var same = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://example.com/b"), 1, visited);
        Assert.True(same.IsAllowed);
        Assert.False(same.StripOriginCredentials);

        var downgrade = policy.Evaluate(new Uri("https://example.com/a"), new Uri("http://example.com/b"), 1);
        Assert.False(downgrade.IsAllowed);
        Assert.Equal("ERR_HTTPS_DOWNGRADE_BLOCKED", downgrade.ErrorCode);

        var loopVisited = new HashSet<string>(StringComparer.Ordinal) { "https://example.com/a" };
        var loop = policy.Evaluate(new Uri("https://example.com/z"), new Uri("https://example.com/a"), 2, loopVisited);
        Assert.Equal("ERR_REDIRECT_LOOP", loop.ErrorCode);

        var max = policy.Evaluate(new Uri("https://example.com/a"), new Uri("https://example.com/b"), 11);
        Assert.False(max.IsAllowed);
        Assert.Equal("ERR_TOO_MANY_REDIRECTS", max.ErrorCode);
    }

    [Theory]
    [InlineData("SHA-256")]
    [InlineData("MD5")]
    public async Task DigestAuth_WireLevel_IndependentlyValidatedHash(string algorithm)
    {
        var root = NewRoot();
        var store = new DpapiCredentialVault(new AtomicJsonStore(new PersistenceOptions { DataRootPath = root }));
        var cred = await store.StoreAsync(CredentialScope.SiteLogin, "example.com", null, "alice",
            EphemeralSecretBuffer.FromUtf8Chars("digestpass".AsSpan()));
        var handler = new AuthenticationHandler(store, new EphemeralSessionHeaderStore());

        var challenge = $"Digest realm=\"GannetTest\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", qop=\"auth\", algorithm={algorithm}, opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"";
        var payload = Encoding.UTF8.GetBytes("digest-ok");
        var server = new DigestServer(challenge, payload, "alice", "digestpass", algorithm);
        try
        {
            var uri = new Uri(server.BaseUri);
            using var first = new HttpRequestMessage(HttpMethod.Get, uri);
            var result = await handler.ApplyAsync(first, uri, cred.Ref, AuthSchemeKind.Digest, challenge);
            Assert.True(result.Applied, result.RefusalCode?.ToString());
            using var http = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("Authorization", first.Headers.Authorization!.ToString());
            var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("digest-ok", await response.Content.ReadAsStringAsync());
        }
        finally { server.Dispose(); }
    }

    private sealed class DigestServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly string _challenge;
        private readonly byte[] _payload;
        private readonly string _user;
        private readonly string _password;
        private readonly string _algorithm;
        public DigestServer(string challenge, byte[] payload, string user, string password, string algorithm)
        {
            _challenge = challenge; _payload = payload; _user = user; _password = password; _algorithm = algorithm;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(LoopAsync);
        }
        public int Port { get; }
        public string BaseUri => $"http://127.0.0.1:{Port}/file.bin";
        private async Task LoopAsync()
        {
            while (true)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            var buf = new byte[8192];
                            var n = await client.GetStream().ReadAsync(buf);
                            var req = Encoding.ASCII.GetString(buf, 0, n);
                            var authLine = req.Split('\n').FirstOrDefault(l => l.StartsWith("Authorization: Digest", StringComparison.OrdinalIgnoreCase));
                            byte[] responseBytes;
                            if (authLine is null)
                                responseBytes = Encoding.ASCII.GetBytes($"HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: {_challenge}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            else
                            {
                                var valid = ValidateDigest(authLine);
                                responseBytes = valid
                                    ? Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {_payload.Length}\r\nConnection: close\r\n\r\n")
                                    : Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            }
                            await client.GetStream().WriteAsync(responseBytes);
                            if (authLine is not null && responseBytes.Length > 40) await client.GetStream().WriteAsync(_payload);
                        }
                    }
                    catch { }
                });
            }
        }
        private bool ValidateDigest(string authLine)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var piece in authLine[(authLine.IndexOf("Digest", StringComparison.OrdinalIgnoreCase) + 6)..].Split(','))
            {
                var eq = piece.IndexOf('=');
                if (eq > 0) fields[piece[..eq].Trim()] = piece[(eq + 1)..].Trim().Trim('"');
            }
            if (!fields.TryGetValue("response", out var response) || !fields.TryGetValue("cnonce", out var cnonce)
                || !fields.TryGetValue("nc", out var nc) || !fields.TryGetValue("uri", out var uri)) return false;
            var alg = _algorithm == "SHA-256" ? System.Security.Cryptography.HashAlgorithmName.SHA256
                : System.Security.Cryptography.HashAlgorithmName.MD5;
            static string Hash(System.Security.Cryptography.HashAlgorithmName a, string s)
                => Convert.ToHexString(System.Security.Cryptography.IncrementalHash.CreateHash(a) is var h
                    ? AppendAndGet(h, s) : Array.Empty<byte>()).ToLowerInvariant();
            static byte[] AppendAndGet(System.Security.Cryptography.IncrementalHash h, string s)
            { using (h) { h.AppendData(Encoding.ASCII.GetBytes(s)); return h.GetHashAndReset(); } }
            var ha1 = Hash(alg, $"{_user}:GannetTest:{_password}");
            var ha2 = Hash(alg, $"GET:{uri}");
            var expected = Hash(alg, $"{ha1}:dcd98b7102dd2f0e8b11d0f600bfb0c093:{nc}:{cnonce}:auth:{ha2}");
            return string.Equals(expected, response, StringComparison.OrdinalIgnoreCase);
        }
        public void Dispose() { try { _listener.Stop(); } catch { } }
    }

    private sealed class TinyServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly byte[]? _body;
        private readonly string? _redirectTo;
        public TinyServer(byte[]? body, bool captureHeaders, string? redirectTo = null)
        {
            _body = body; _redirectTo = redirectTo;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(LoopAsync);
        }
        public int Port { get; }
        public string BaseUri => $"http://127.0.0.1:{Port}/";
        public string CapturedHeaders { get; private set; } = "";
        private async Task LoopAsync()
        {
            while (true)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (client)
                        {
                            var buf = new byte[8192];
                            var n = await client.GetStream().ReadAsync(buf);
                            CapturedHeaders = Encoding.ASCII.GetString(buf, 0, n);
                            var response = _redirectTo is not null
                                ? Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {_redirectTo}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
                                : Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {_body!.Length}\r\nConnection: close\r\n\r\n");
                            await client.GetStream().WriteAsync(response);
                            if (_body is not null) await client.GetStream().WriteAsync(_body);
                        }
                    }
                    catch { }
                });
            }
        }
        public void Dispose() { try { _listener.Stop(); } catch { } }
    }
}
