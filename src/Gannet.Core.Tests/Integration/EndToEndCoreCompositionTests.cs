using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.AppConfiguration;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Categories;
using Gannet.Core.Diagnostics;
using Gannet.Core.Engine;
using Gannet.Core.Errors;
using Gannet.Core.I18n;
using Gannet.Core.Install;
using Gannet.Core.MediaCapture;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Gannet.Core.Tests.Scheduling;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Integration;

/// <summary>
/// WP-6.4: real production Core classes wired end-to-end. No mocks hide the
/// seams between subsystems; only external clocks/power/handlers are faked.
/// </summary>
public class EndToEndCoreCompositionTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp64-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    [Fact]
    public async Task Scenario1_BrowserToDiskSecurePipeline()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            const int seed = 19;
            const int length = 4 * 1024 * 1024;
            using var server = new LoopbackHttpServer(length, seed);
            var expectedHash = Sha256(TestContent.MakeContent(length, seed));

            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new { Language = "en" });
            await store.SaveAsync("downloads.json", "downloads", 1, new { Count = 1 });

            // BrowserBridge: encode -> decode real frame.
            var clock = TimeProvider.System;
            var protocol = new NativeMessagingProtocolV1(clock);
            // The framer intentionally blocks loopback under BrowserCaptured (SSRF hardening),
            // so the wire envelope carries a public origin; the transfer itself uses loopback.
            var envelope = new NativeMessageEnvelopeV1(1, NativeMessageType.CaptureDownload, "e2e-1",
                DateTimeOffset.UtcNow,
                JsonDocument.Parse("""{"url":"https://cdn.test/report.pdf"}""").RootElement.Clone());
            var wire = new MemoryStream();
            await protocol.WriteFrameAsync(wire, envelope);
            wire.Position = 0;
            var decoded = await protocol.ReadFrameAsync(wire);
            Assert.Equal(NativeMessageType.CaptureDownload, decoded.Type);
            var blockedWire = new MemoryStream();
            await protocol.WriteFrameAsync(blockedWire, envelope with
            {
                Payload = JsonDocument.Parse(JsonSerializer.Serialize(new { url = server.Url.ToString() }))
                    .RootElement.Clone()
            });
            blockedWire.Position = 0;
            await Assert.ThrowsAsync<NativeProtocolException>(() => protocol.ReadFrameAsync(blockedWire));

            var url = decoded.Payload.GetProperty("url").GetString()!;
            Assert.Equal("https://cdn.test/report.pdf", url);
            var decision = await new BrowserCaptureDecisionEngine(clock).EvaluateAsync(
                new CaptureCandidate(url, "report.pdf", "application/pdf", length),
                new BrowserCaptureConfig(true, false, 1024, Array.Empty<string>(),
                    new[] { "pdf" }, new[] { "application/pdf" }, TimeSpan.FromMilliseconds(1500), 50));
            Assert.Equal(CaptureDecisionReason.Capture, decision.Reason);

            // Header handoff: secret goes only to RAM store.
            using var headers = new EphemeralSessionHeaderStore(clock);
            var id = Guid.NewGuid();
            var sanitized = new BrowserHeaderSanitizerAndHandoff(headers).Sanitize(
                id, server.Url, new Dictionary<string, string>
                {
                    ["Cookie"] = "sid=e2e-secret-999",
                    ["User-Agent"] = "Gannet-E2E",
                    ["X-Junk"] = "drop-me"
                });
            Assert.True(sanitized.HasSessionCookieInRam);
            Assert.Equal(1, headers.ActiveEntryCount);

            // Categories -> Queue -> Engine -> Security -> Persistence.
            var matcher = new CategoryMatcher(new JsonCategoryRepository(store));
            var categories = await matcher.InitializeAsync();
            var match = matcher.Match("report.pdf", "application/pdf");
            Assert.Equal(WellKnownCategoryIds.Documents, match.CategoryId);
            var destination = matcher.BuildSafeFolder(match.CategoryName, root);
            Directory.CreateDirectory(destination);

            var guard = new SafeFileGuard();
            var journal = new CheckpointJournal(options, clock);
            var redirects = new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                new UrlValidationContext(UrlSourceKind.UserTypedDirect));
            var router = new HybridDownloadRouter(new UrlGuard(), redirects, headers,
                new FilenameSanitizer(), guard, journal, new MotwWriter());
            var request = new DownloadTransferRequest(id, server.Url, destination, "report.pdf", length);
            var result = await router.ExecuteAsync(request);
            Assert.True(result.State == DownloadLifecycleState.Completed,
                $"state={result.State} error={result.ErrorCode} reason={result.Reason}");
            Assert.NotNull(result.FinalFilePath);
            var bytes = await File.ReadAllBytesAsync(result.FinalFilePath!);
            Assert.Equal(length, bytes.Length);
            Assert.Equal(expectedHash, Sha256(bytes));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
            Assert.Equal(0, headers.ActiveEntryCount);
            Assert.Contains(server.ReceivedHeaders,
                h => string.Equals(h["Cookie"], "sid=e2e-secret-999", StringComparison.Ordinal));

            // Diagnostics: redacted logger + health + real zip bundle.
            var logDir = Path.Combine(root, "logs");
            await using (var logger = new RedactedRollingFileLogger(logDir))
            {
                await logger.WriteAsync(DiagnosticLogLevel.Info, "Cookie: sid=e2e-secret-999");
                await logger.WriteAsync(DiagnosticLogLevel.Info, "Downloaded report.pdf");
                var report = await new DiagnosticsHealthService(store, root).RunAsync();
                Assert.Equal(HealthCheckSeverity.Healthy, report.OverallSeverity);
                var bundleDir = Path.Combine(root, "bundle");
                var exported = await new DiagnosticsBundleExporter().ExportAsync(bundleDir, report,
                    await logger.ReadRecentEntriesAsync(50));
                Assert.True(exported.IsSuccess, exported.Reason);
                using var zip = System.IO.Compression.ZipFile.OpenRead(exported.BundlePath!);
                foreach (var entry in zip.Entries)
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    Assert.DoesNotContain("e2e-secret-999", await reader.ReadToEndAsync());
                }
            }
            var logged = string.Join("\n", Directory.GetFiles(logDir, "gannet.log*")
                .SelectMany(f => File.ReadAllLines(f)));
            Assert.DoesNotContain("e2e-secret-999", logged);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task Scenario2_SyncQueuePowerGuardAndLocalization()
    {
        var root = NewRoot();
        try
        {
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero));
            using var etag = new ETagServer();
            var queues = new RecordingQueueManager();
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            var sync = new HttpPeriodicSyncExecutor();
            await using var engine = new Gannet.Core.Schedules.ScheduleEngine(
                new JsonScheduleRepository(store), queues, sync, clock, TimeZoneInfo.Utc);
            await engine.InitializeAsync();
            await engine.CreateScheduleAsync(new ScheduleDefinition(
                Guid.NewGuid(), "Sync", ScheduleKind.PeriodicSync, Guid.NewGuid(), true,
                new TimeOnly(0, 0), null, ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly,
                SyncInterval: TimeSpan.FromMinutes(5), TargetUrl: etag.Uri.ToString(),
                LastTriggeredSlotUtc: clock.GetUtcNow().AddMinutes(-6)));
            await engine.EvaluateNowAsync();
            Assert.True(etag.Requests > 0, "periodic sync did not call the loopback server");
            Assert.NotEmpty(queues.Enqueued);

            // Power guard: cancel at 10 s -> no execution; advance 60 s -> exactly once.
            var executor = new FakeSystemPowerExecutor();
            await using (var guard = new PowerActionGuard(clock, executor))
            {
                Assert.True(await guard.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem,
                    "maintenance", TimeSpan.FromSeconds(60)));
                clock.Advance(TimeSpan.FromSeconds(50));
                await guard.TickAsync();
                Assert.True(guard.CancelCountdown("user_cancel"));
                clock.Advance(TimeSpan.FromSeconds(20));
                await guard.TickAsync();
                Assert.Equal(0, executor.Calls);
            }
            var executor2 = new FakeSystemPowerExecutor();
            await using (var guard2 = new PowerActionGuard(clock, executor2))
            {
                Assert.True(await guard2.RequestPowerActionAsync(PostQueueActionKind.ShutdownSystem,
                    "maintenance", TimeSpan.FromSeconds(60)));
                clock.Advance(TimeSpan.FromSeconds(60));
                await guard2.TickAsync();
                Assert.Equal(1, executor2.Calls);
            }

            var localization = new LocalizationService();
            foreach (var culture in new[] { "en-US", "qps-ploc", "qps-plocm" })
            {
                localization.SetCulture(culture);
                foreach (var key in new[] { "Status.Downloading", "Status.Completed", "UX.Retry",
                             "Error.ErrBrowserDisconnected.Title", "Error.ErrInterruptedUpgrade.Message" })
                {
                    var value = localization.GetString(key);
                    Assert.False(string.IsNullOrWhiteSpace(value), $"{culture}/{key}");
                    Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(value));
                }
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task Scenario3_InterruptedUpgradeRollbackAndCorruptStoreSelfRepair()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            await store.SaveAsync("settings.json", "settings", 1, new { Language = "en" });
            await store.SaveAsync("downloads.json", "downloads", 1, new { Count = 1 });
            await store.SaveAsync("queues.json", "queues", 1, new { Queues = 1 });
            await store.SaveAsync("categories.json", "categories", 1, new { Categories = 6 });
            await store.SaveAsync("schedules.json", "schedules", 1, new { Schedules = 0 });
            var userFile = Path.Combine(root, "user-file.pdf");
            var original = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            await File.WriteAllBytesAsync(userFile, original);

            var upgrade = new UpgradeTransactionManager(options, store);
            var backup = await upgrade.BeginUpgradeBackupAsync("1.0.0", "2.0.0");
            Assert.NotEmpty(backup.Files);

            await File.WriteAllTextAsync(Path.Combine(options.StateDirectory, "settings.json"), "CORRUPT");
            File.Delete(Path.Combine(options.StateDirectory, "queues.json"));
            var orphan = Path.Combine(options.StateDirectory, "orphan.tmp");
            await File.WriteAllTextAsync(orphan, "junk");

            var recovery = new RecoveryCoordinator(options, store, new SchemaMigrator(options, store),
                new CheckpointJournal(options));
            var repair = new SelfRepairService(store, recovery, upgrade, options.StateDirectory);
            var report = await repair.RunSelfRepairAsync();
            Assert.True(report.IsSuccess, report.Reason);

            var settings = await store.LoadAsync<JsonElement>("settings.json");
            Assert.Equal(StoreLoadStatus.Valid, settings.Status);
            var queues = await store.LoadAsync<JsonElement>("queues.json");
            Assert.Equal(StoreLoadStatus.Valid, queues.Status);
            Assert.False(File.Exists(orphan));
            Assert.Equal(original, await File.ReadAllBytesAsync(userFile));

            var health = await new InstallHealthCheck(store).RunAsync(root, root);
            Assert.True(health.Healthy, health.Reason);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Scenario4_SecurityAndErrorCatalogCrossCheck()
    {
        var blocked = new RedirectPolicy().Evaluate(new Uri("https://cdn.test/a"),
            new Uri("http://169.254.169.254/latest/meta-data"), 1);
        Assert.False(blocked.IsAllowed);

        var drm = new DrmDetectionPolicy().InspectDash("""
            <MPD><Period><AdaptationSet><ContentProtection schemeIdUri="urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed"/></AdaptationSet></Period></MPD>
            """);
        Assert.True(drm.IsProtected);
        Assert.Equal(DrmSchemeKind.Widevine, drm.Scheme);

        var seed = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var message = Encoding.UTF8.GetBytes("payload");
        var signature = new byte[64];
        Assert.False(Ed25519Verifier.Verify(seed, message, signature));

        foreach (var code in new[]
                 {
                     GannetErrorCode.ErrSsrfBlocked, GannetErrorCode.ErrTlsValidationFailed,
                     GannetErrorCode.ErrUnencryptedFtpWarning, GannetErrorCode.ErrCorruptData
                 })
        {
            var descriptor = ErrorCatalog.Get(code);
            Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(descriptor.Title));
            Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(descriptor.Message));
            Assert.True(Pseudolocalizer.Pseudolocalize(descriptor.Message).Length >= descriptor.Message.Length * 1.4);
        }
        var drmNotice = CoreStringCatalog.GetString("Notice.ERR_DRM_PROTECTED");
        Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(drmNotice));
        Assert.True(Pseudolocalizer.Pseudolocalize(drmNotice).Length >= drmNotice.Length * 1.4);
    }
}
