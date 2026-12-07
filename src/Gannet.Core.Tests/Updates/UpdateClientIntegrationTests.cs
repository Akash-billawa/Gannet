using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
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
        HttpMessageHandler handler, UpdatePolicyState? policy = null, TimeSpan? manifestTimeout = null)
    {
        var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
            clock, new StubAuthenticode(), null, true);
        return new UpdateClient(verifier, store, new HttpClient(handler), clock, null, policy,
            manifestTimeout: manifestTimeout);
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
    public async Task OfflineCheckFailure_ReturnsFailedWithoutCreatingStagedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-offline-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var handler = new DelegateHandler(_ => throw new HttpRequestException("Network unreachable"));
            var client = NewClient(new AtomicJsonStore(options), clock, handler);

            var result = await client.CheckForUpdatesAsync(
                new Uri("https://updates.example.test/stable.json"), "1.5.0");

            Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
            Assert.Equal("ERR_SERVER_UNAVAILABLE", result.ErrorCode);
            Assert.Null(result.Manifest);
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ManifestCheck_HangingServer_TimesOutAsFailed()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-timeout-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            using var handler = new DelayUntilCancelledHandler();
            var client = NewClient(new AtomicJsonStore(options), clock, handler,
                manifestTimeout: TimeSpan.FromMilliseconds(500));

            var sw = Stopwatch.StartNew();
            var result = await client.CheckForUpdatesAsync(
                new Uri("https://example.com/stable.json"), "1.0.0", isManualCheck: true);
            sw.Stop();

            Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
            Assert.Equal("ERR_SERVER_UNAVAILABLE", result.ErrorCode);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Elapsed {sw.Elapsed}");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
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
    public async Task CheckForUpdates_KeepsAutoCheckOptInChangedWhileRequestIsInFlight()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-merge-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = root };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var manifest = new UpdateManifest("1.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", "https://updates.gannet.app/Gannet-1.0.0.exe",
                new string('A', 64), 4096);
            var body = JsonSerializer.SerializeToUtf8Bytes(Sign(manifest));
            using var handler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(body)
            });

            var store = new AtomicJsonStore(options);
            // Stale in-memory copy: the client started before the user opted in.
            var client = NewClient(store, clock, handler, new UpdatePolicyState(AutoCheckEnabled: false));

            // The Updates page tick was persisted while the check was running.
            await store.SaveAsync("update_state.json", "update-state", 1,
                new UpdatePolicyState(AutoCheckEnabled: true));

            var result = await client.CheckForUpdatesAsync(
                new Uri("https://updates.gannet.app/stable.json"), "1.0.0", isManualCheck: true);

            Assert.Equal(UpdateCheckOutcome.UpToDate, result.Outcome);
            Assert.True(client.Policy.AutoCheckEnabled);
            var loaded = await store.LoadAsync<UpdatePolicyState>("update_state.json");
            Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
            Assert.True(loaded.Value!.AutoCheckEnabled);
            Assert.Equal(clock.GetUtcNow(), loaded.Value.LastCheckedUtc);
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

    [Fact]
    public async Task RedirectOnDownload_Follows302AndRecordsFinalUrl()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-redir-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[128 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var initialUri = new Uri("https://updates.example.test/download");
            var finalUri = new Uri("https://cdn.example.test/releases/installer-2.0.0.exe");
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", initialUri.ToString(), hash, payload.Length);

            var handler = new DelegateHandler(req =>
            {
                if (req.RequestUri == initialUri)
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location = finalUri;
                    return redirect;
                }
                if (req.RequestUri == finalUri)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(payload)
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, false);
            var client = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(handler), clock, null, null);

            var result = await client.DownloadAndStageUpdateAsync(manifest, initialUri, root,
                requirePublisherSignature: true, progress: null);

            Assert.True(result.IsSuccess, result.Reason);
            Assert.Equal(finalUri.ToString(), result.FinalUrl);
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.StagedPath!));
            Assert.NotNull(result.Verification);
            Assert.True(result.Verification!.SizeOk);
            Assert.True(result.Verification.Sha256Ok);
            Assert.Equal(PublisherSignatureStatus.Valid, result.Verification.PublisherSignature);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task RangeResume_AppendsPartialContent_AndRestartsWhenServerIgnoresRange()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-resume-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[192 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var installerUri = new Uri("https://updates.example.test/installer.exe");
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", installerUri.ToString(), hash, payload.Length);

            var partPath = Path.Combine(root, "update-2.0.0.exe.rdmpart");
            var split = 64 * 1024;
            await File.WriteAllBytesAsync(partPath, payload.AsSpan(0, split).ToArray());

            RangeHeaderValue? seenRange = null;
            var resumeHandler = new DelegateHandler(req =>
            {
                seenRange = req.Headers.Range;
                var remaining = payload.AsSpan(split).ToArray();
                var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(remaining)
                };
                resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(split, payload.Length - 1, payload.Length);
                return resp;
            });

            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, false);
            var resumeClient = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(resumeHandler), clock, null, null);
            var resumed = await resumeClient.DownloadAndStageUpdateAsync(manifest, installerUri, root,
                requirePublisherSignature: true, progress: null);

            Assert.NotNull(seenRange);
            Assert.Equal(split, seenRange!.Ranges.Single().From);
            Assert.True(resumed.IsSuccess, resumed.Reason);
            Assert.True(resumed.Resumed);
            Assert.False(resumed.Restarted);
            Assert.Equal(payload, await File.ReadAllBytesAsync(resumed.StagedPath!));

            // Now test server ignoring Range (200 OK): pre-seed stale partial bytes and verify full restart.
            File.Delete(resumed.StagedPath!);
            await File.WriteAllBytesAsync(partPath, new byte[] { 1, 2, 3, 4 });
            var ignoreRangeHandler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            });

            var restartClient = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(ignoreRangeHandler), clock, null, null);
            var restarted = await restartClient.DownloadAndStageUpdateAsync(manifest, installerUri, root,
                requirePublisherSignature: true, progress: null);

            Assert.True(restarted.IsSuccess, restarted.Reason);
            Assert.False(restarted.Resumed);
            Assert.True(restarted.Restarted);
            Assert.Equal(payload, await File.ReadAllBytesAsync(restarted.StagedPath!));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task InsufficientDiskSpace_ReturnsDiskFullWithoutCreatingPartial()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-disk-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", "https://updates.example.test/installer.exe",
                new string('A', 64), 1024 * 1024);

            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, false);
            var client = new UpdateClient(verifier, new AtomicJsonStore(options),
                new HttpClient(new AutoRedirectHandler()), clock, null, null, _ => 512);

            var stagingDir = Path.Combine(root, "staging");
            var result = await client.DownloadAndStageUpdateAsync(manifest, new Uri(manifest.InstallerUrl), stagingDir,
                requirePublisherSignature: true, progress: null);

            Assert.False(result.IsSuccess);
            Assert.Equal("ERR_DISK_FULL", result.ErrorCode);
            Assert.Equal(512, result.AvailableBytes);
            Assert.True(result.RequiredBytes > result.AvailableBytes);
            Assert.False(File.Exists(Path.Combine(stagingDir, "update-2.0.0.exe.rdmpart")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task UnsignedPublisher_RequiresExplicitOptOut()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-pub-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[64 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var uri = new Uri("https://updates.example.test/installer.exe");
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", uri.ToString(), hash, payload.Length);

            var handler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload)
            });
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(AuthenticodeStatus.Unsigned), null, false);
            var client = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(handler), clock, null, null);

            var denied = await client.DownloadAndStageUpdateAsync(manifest, uri, root,
                requirePublisherSignature: true, progress: null);
            Assert.False(denied.IsSuccess);
            Assert.Equal("ERR_UPDATE_AUTHENTICODE_INVALID", denied.ErrorCode);
            Assert.Equal(PublisherSignatureStatus.None, denied.Verification?.PublisherSignature);

            var allowed = await client.DownloadAndStageUpdateAsync(manifest, uri, root,
                requirePublisherSignature: false, progress: null);
            Assert.True(allowed.IsSuccess, allowed.Reason);
            Assert.NotNull(allowed.Verification);
            Assert.True(allowed.Verification!.SizeOk);
            Assert.True(allowed.Verification.Sha256Ok);
            Assert.True(allowed.Verification.ManifestSignatureOk);
            Assert.Equal(PublisherSignatureStatus.None, allowed.Verification.PublisherSignature);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ProgressReportedMonotonic_AndNullTotalWhenContentLengthUnknown()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-prog-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[192 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var uri = new Uri("https://updates.example.test/installer.exe");
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", uri.ToString(), hash, payload.Length);

            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, false);

            // Known Content-Length with chunked reads
            var knownEvents = new List<UpdateProgress>();
            var knownHandler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ChunkedStreamContent(payload, chunkSize: 32 * 1024, includeContentLength: true)
            });
            var knownClient = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(knownHandler), clock, null, null);
            var knownResult = await knownClient.DownloadAndStageUpdateAsync(manifest, uri, root,
                requirePublisherSignature: true, progress: new SyncProgress(knownEvents));

            Assert.True(knownResult.IsSuccess, knownResult.Reason);
            Assert.Contains(knownEvents, p => p.Stage == UpdateStage.Downloading);
            Assert.Contains(knownEvents, p => p.Stage == UpdateStage.Verifying);
            Assert.Equal(UpdateStage.ReadyToInstall, knownEvents[^1].Stage);
            Assert.Equal(payload.Length, knownEvents[^1].BytesDownloaded);
            for (var i = 1; i < knownEvents.Count; i++)
                Assert.True(knownEvents[i].BytesDownloaded >= knownEvents[i - 1].BytesDownloaded);
            Assert.All(knownEvents, p => Assert.Equal(payload.Length, p.TotalBytes));

            // Unknown Content-Length -> TotalBytes and TimeLeft are null
            File.Delete(knownResult.StagedPath!);
            var unknownEvents = new List<UpdateProgress>();
            var unknownHandler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ChunkedStreamContent(payload, chunkSize: 32 * 1024, includeContentLength: false)
            });
            var unknownClient = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(unknownHandler), clock, null, null);
            var unknownResult = await unknownClient.DownloadAndStageUpdateAsync(manifest, uri, root,
                requirePublisherSignature: true, progress: new SyncProgress(unknownEvents));

            Assert.True(unknownResult.IsSuccess, unknownResult.Reason);
            Assert.Contains(unknownEvents, p => p.Stage == UpdateStage.Downloading);
            Assert.All(unknownEvents, p =>
            {
                Assert.Null(p.TotalBytes);
                Assert.Null(p.TimeLeft);
            });
            for (var i = 1; i < unknownEvents.Count; i++)
                Assert.True(unknownEvents[i].BytesDownloaded >= unknownEvents[i - 1].BytesDownloaded);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task Cancellation_RethrowsAndPreservesPartialForResume()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp61-cancel-" + Guid.NewGuid().ToString("N"));
        var options = new PersistenceOptions { DataRootPath = Path.Combine(root, "state") };
        Directory.CreateDirectory(options.StateDirectory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        try
        {
            var payload = new byte[128 * 1024];
            RandomNumberGenerator.Fill(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            var uri = new Uri("https://updates.example.test/installer.exe");
            var manifest = new UpdateManifest("2.0.0", "stable", clock.GetUtcNow(),
                DateTimeOffset.Parse("2027-01-01Z"), "notes", uri.ToString(), hash, payload.Length);

            using var cts = new CancellationTokenSource();
            var events = new List<UpdateProgress>();
            var progress = new SyncProgress(p =>
            {
                events.Add(p);
                if (p.Stage == UpdateStage.Downloading && p.BytesDownloaded > 0)
                    cts.Cancel();
            });

            var handler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ChunkedStreamContent(payload, chunkSize: 32 * 1024, includeContentLength: true)
            });
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey },
                clock, new StubAuthenticode(), null, false);
            var client = new UpdateClient(verifier, new AtomicJsonStore(options), new HttpClient(handler), clock, null, null);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.DownloadAndStageUpdateAsync(manifest, uri, root,
                    requirePublisherSignature: true, progress: progress, ct: cts.Token));

            var partPath = Path.Combine(root, "update-2.0.0.exe.rdmpart");
            Assert.True(File.Exists(partPath));
            Assert.True(new FileInfo(partPath).Length > 0);
            Assert.Equal(UpdateStage.Cancelled, events[^1].Stage);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private sealed class AutoRedirectHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class DelayUntilCancelledHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var response = _handler(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }

    private sealed class ChunkedStreamContent : HttpContent
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;
        private readonly bool _includeContentLength;

        public ChunkedStreamContent(byte[] data, int chunkSize, bool includeContentLength)
        {
            _data = data;
            _chunkSize = chunkSize;
            _includeContentLength = includeContentLength;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            for (var offset = 0; offset < _data.Length; offset += _chunkSize)
            {
                var count = Math.Min(_chunkSize, _data.Length - offset);
                await stream.WriteAsync(_data.AsMemory(offset, count)).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
            => Task.FromResult<Stream>(new ChunkedReadStream(_data, _chunkSize));

        protected override bool TryComputeLength(out long length)
        {
            if (_includeContentLength)
            {
                length = _data.Length;
                return true;
            }
            length = 0;
            return false;
        }
    }

    private sealed class ChunkedReadStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;
        private int _offset;

        public ChunkedReadStream(byte[] data, int chunkSize)
        {
            _data = data;
            _chunkSize = chunkSize;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _offset; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset >= _data.Length) return 0;
            var toCopy = Math.Min(Math.Min(count, _chunkSize), _data.Length - _offset);
            Buffer.BlockCopy(_data, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (_offset >= _data.Length) return ValueTask.FromResult(0);
            var toCopy = Math.Min(Math.Min(buffer.Length, _chunkSize), _data.Length - _offset);
            _data.AsSpan(_offset, toCopy).CopyTo(buffer.Span);
            _offset += toCopy;
            return ValueTask.FromResult(toCopy);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SyncProgress : IProgress<UpdateProgress>
    {
        private readonly Action<UpdateProgress> _onReport;
        public SyncProgress(List<UpdateProgress> target) => _onReport = target.Add;
        public SyncProgress(Action<UpdateProgress> onReport) => _onReport = onReport;
        public void Report(UpdateProgress value) => _onReport(value);
    }

    private sealed class StubAuthenticode : IAuthenticodeVerifier
    {
        private readonly AuthenticodeStatus _status;
        public StubAuthenticode(AuthenticodeStatus status = AuthenticodeStatus.Valid) => _status = status;
        public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
            CancellationToken ct = default)
            => Task.FromResult(new AuthenticodeVerificationResult(_status, "Stub", new string('A', 40), null));
    }
}
