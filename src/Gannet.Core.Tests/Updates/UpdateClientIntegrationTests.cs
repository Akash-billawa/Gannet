using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.Persistence;
using Gannet.Core.Tests.Persistence;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Updates;

internal sealed class UpdateServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private byte[] _body = Array.Empty<byte>();
    private string _contentType = "application/json";

    public UpdateServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(ServeAsync);
    }

    public int Port { get; }
    public Uri Uri(string path) => new($"http://127.0.0.1:{Port}{path}");
    public void Serve(byte[] body, string contentType) { _body = body; _contentType = contentType; }
    public string LastHeaders { get; private set; } = "";
    public string LastRequestLine { get; private set; } = "";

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
                        var buffer = new byte[16384];
                        var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
                        var raw = Encoding.ASCII.GetString(buffer, 0, read);
                        LastRequestLine = raw.Split('\r')[0];
                        LastHeaders = raw;
                        var header = $"HTTP/1.1 200 OK\r\nContent-Type: {_contentType}\r\nContent-Length: {_body.Length}\r\nConnection: close\r\n\r\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
                        if (_body.Length > 0) await stream.WriteAsync(_body).ConfigureAwait(false);
                        await stream.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch { }
            });
        }
    }

    public void Dispose() { try { _listener.Stop(); } catch { } }
}

public class UpdateClientIntegrationTests
{
    private static readonly byte[] Seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
    private const string KeyId = "test-release-key";
    private static readonly byte[] PublicKey = Ed25519TestSigner.PublicKey(Seed);

    private static SignedUpdateEnvelope Sign(UpdateManifest manifest)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest);
        return new SignedUpdateEnvelope(KeyId, Convert.ToBase64String(Ed25519TestSigner.Sign(Seed, payload)),
            Convert.ToBase64String(payload));
    }

    private static UpdateClient NewClient(IAtomicJsonStore store, FakeTimeProvider clock,
        HttpMessageHandler handler, UpdatePolicyState? policy = null)
    {
        var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
            clock, new StubAuthenticode(), null, true);
        return new UpdateClient(verifier, store, new HttpClient(handler), clock, null, policy);
    }

    [Fact]
    public async Task ZeroTelemetryWireAudit_OnlyAcceptAndMinimalUserAgent()
    {
        using var server = new UpdateServer();
        var options = new PersistenceOptions { DataRootPath = Path.Combine(Path.GetTempPath(), "gannet-wp61-client-" + Guid.NewGuid().ToString("N")) };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var manifest = new UpdateManifest("2.0.0", "stable", DateTimeOffset.UtcNow,
                DateTimeOffset.Parse("2027-01-01Z"), "notes", server.Uri("/installer.exe").ToString(),
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1 })), 1);
            server.Serve(JsonSerializer.SerializeToUtf8Bytes(Sign(manifest)), "application/json");
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            var client = NewClient(new AtomicJsonStore(options), clock, handler);
            await client.CheckForUpdatesAsync(server.Uri("/manifest.json"), "1.5.0");

            Assert.Contains("Accept: application/json", server.LastHeaders, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("User-Agent: Gannet-Updater/1.5.0", server.LastHeaders, StringComparison.OrdinalIgnoreCase);
            foreach (var forbidden in new[] { "Cookie", "Authorization", "X-Machine-Id", "X-Client-Id" })
                Assert.DoesNotContain(forbidden, server.LastHeaders, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("?", server.LastRequestLine, StringComparison.Ordinal);
        }
        finally { try { Directory.Delete(options.DataRootPath, true); } catch { } }
    }

    [Fact]
    public async Task OptInWeeklyGate_AndSnoozeRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var options = new PersistenceOptions { DataRootPath = root };
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var store = new AtomicJsonStore(options);
            var client = NewClient(store, clock, new AutoRedirectHandler());
            Assert.False(client.ShouldRunScheduledCheck(clock.GetUtcNow().AddDays(30)));

            var enabled = new UpdatePolicyState(AutoCheckEnabled: true);
            var opted = NewClient(store, clock, new AutoRedirectHandler(), enabled);
            Assert.True(opted.ShouldRunScheduledCheck(clock.GetUtcNow())); // never checked: fires once

            var afterCheck = NewClient(store, clock, new AutoRedirectHandler(),
                enabled with { LastCheckedUtc = clock.GetUtcNow() });
            clock.Advance(TimeSpan.FromDays(6) + TimeSpan.FromHours(23));
            Assert.False(afterCheck.ShouldRunScheduledCheck(clock.GetUtcNow()));
            clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
            Assert.True(afterCheck.ShouldRunScheduledCheck(clock.GetUtcNow()));

            await opted.SnoozeUpdateAsync(new SemanticVersion(2, 0, 0));
            var loaded = await store.LoadAsync<UpdatePolicyState>("update_state.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.Equal("2.0.0", loaded.Value!.SnoozedVersion);
            Assert.Equal(clock.GetUtcNow() + TimeSpan.FromDays(7), loaded.Value.SnoozeUntilUtc);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task EndToEndSignedDownload_StagesWithHashThenDeletesOnTamper()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var server = new UpdateServer();
        var staging = Path.Combine(Path.GetTempPath(), "gannet-wp61-e2e-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(staging, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[256 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", server.Uri("/installer.exe").ToString(), hash, payload.Length);
            server.Serve(payload, "application/octet-stream");
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, true);
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            var client = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(handler), clock, null, null);

            var ok = await client.DownloadAndStageUpdateAsync(manifest, server.Uri("/installer.exe"), staging);
            Assert.True(ok.IsSuccess, ok.Reason);
            Assert.Equal(payload, await File.ReadAllBytesAsync(ok.StagedPath!));
            Assert.False(File.Exists(ok.StagedPath + ".rdmpart"));

            var badManifest = manifest with { InstallerSha256 = new string('0', 64) };
            var bad = await client.DownloadAndStageUpdateAsync(badManifest, server.Uri("/installer.exe"), staging);
            Assert.Equal("ERR_UPDATE_HASH_MISMATCH", bad.ErrorCode);
            Assert.False(File.Exists(Path.Combine(staging, "update-2.0.0.exe.rdmpart")));
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    private sealed class AutoRedirectHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class StubAuthenticode : IAuthenticodeVerifier
    {
        public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
            CancellationToken ct = default)
            => Task.FromResult(new AuthenticodeVerificationResult(AuthenticodeStatus.Valid, "Stub", new string('A', 40), null));
    }
}
