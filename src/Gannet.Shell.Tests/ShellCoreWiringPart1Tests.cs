using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Controls;
using Gannet.Core.AppConfiguration;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Categories;
using Gannet.Core.Diagnostics;
using Gannet.Core.Errors;
using Gannet.Core.I18n;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Shell.Services;
using Xunit;

namespace Gannet.Shell.Tests;

public class ShellCoreWiringPart1Tests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp-m3a-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class FakeVault : ICredentialVault
    {
        private readonly Dictionary<string, (CredentialMetadata Meta, string Secret)> _items = new();
        public Task<CredentialMetadata> StoreAsync(CredentialScope scope, string host, int? port, string username,
            EphemeralSecretBuffer secret, CredentialRef? existingRef = null, CancellationToken ct = default)
        {
            var id = existingRef?.Id ?? Guid.NewGuid().ToString("N");
            var meta = new CredentialMetadata(new CredentialRef(id), scope, host, port, username, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            string value = "";
            secret.Expose(bytes => value = Encoding.UTF8.GetString(bytes));
            _items[id] = (meta, value!);
            return Task.FromResult(meta);
        }
        public Task<bool> ExistsAsync(CredentialRef reference, CancellationToken ct = default)
            => Task.FromResult(_items.ContainsKey(reference.Id));
        public Task<CredentialMetadata?> GetMetadataAsync(CredentialRef reference, CancellationToken ct = default)
            => Task.FromResult(_items.TryGetValue(reference.Id, out var v) ? v.Meta : null);
        public Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CredentialMetadata>>(_items.Values
                .Where(v => scope is null || v.Meta.Scope == scope).Select(v => v.Meta).ToArray());
        public Task<(bool Found, TResult? Result)> UseSecretAsync<TResult>(CredentialRef reference,
            VaultSecretConsumer<TResult> consumer, CancellationToken ct = default)
        {
            if (!_items.TryGetValue(reference.Id, out var v)) return Task.FromResult<(bool, TResult?)>((false, default));
            using var buffer = EphemeralSecretBuffer.FromUtf8Chars(v.Secret.AsSpan());
            TResult? result = default;
            buffer.Expose(bytes => { result = consumer(v.Meta, bytes); });
            return Task.FromResult<(bool, TResult?)>((true, result));
        }
        public Task<bool> DeleteAsync(CredentialRef reference, CancellationToken ct = default)
            => Task.FromResult(_items.Remove(reference.Id));
        public Task<int> PurgeAllAsync(CancellationToken ct = default)
        {
            var count = _items.Count; _items.Clear(); return Task.FromResult(count);
        }
    }

    [Fact]
    public async Task ShellCoreServices_InitializeAndShutdown_RunsRecoveryPurgesHeadersMarksCleanShutdown()
    {
        var root = NewRoot();
        try
        {
            var services = new ShellCoreServices();
            await services.InitializeAsync(root);
            Assert.NotNull(services.RecoveryReport);
            Assert.NotNull(services.Vault);
            Assert.NotNull(services.Categories);
            using var secret = EphemeralSecretBuffer.FromUtf8Chars("sid=temp");
            services.SessionHeaders.SetHeaders(Guid.NewGuid(), new Uri("https://cdn.test/"), secret);
            Assert.True(services.SessionHeaders.ActiveEntryCount > 0);
            await services.ShutdownAsync();
            Assert.Equal(0, services.SessionHeaders.ActiveEntryCount);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ShellCredentials_StoreProxyAndSiteLogin_UsesVaultRefAndWritesZeroPlaintextToDisk()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            var creds = new ShellCredentialStore(new FakeVault(), store);
            var proxy = await creds.StoreProxyAsync("proxy.test", 8080, "user", "SuperSecret-Password-1");
            var login = await creds.StoreSiteLoginAsync("site.test", 443, "user", "SuperSecret-Password-2");
            Assert.NotEqual(proxy.Ref.Id, login.Ref.Id);
            Assert.Empty((await creds.ListMetadataAsync())
                .Where(m => m.Host == "proxy.test" && m.Username == "SuperSecret-Password-1"));
            var allText = string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .SelectMany(f => { try { return File.ReadAllLines(f); } catch { return Array.Empty<string>(); } }));
            Assert.DoesNotContain("SuperSecret-Password-1", allText);
            Assert.DoesNotContain("SuperSecret-Password-2", allText);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ShellLegacySecretMigration_UpgradesPlaintextPasswordsToVaultAndScrubsSettingsJson()
    {
        var root = NewRoot();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            var vault = new FakeVault();
            var creds = new ShellCredentialStore(vault, store);
            await store.SaveAsync("settings.json", "settings", 1,
                new { ProxyPassword = "LegacyPlaintext-123", Other = "keep" });
            var count = await creds.MigrateLegacyPlaintextAsync("settings.json",
                new Dictionary<string, (CredentialScope, string, int?, string)>
                {
                    ["ProxyPassword"] = (CredentialScope.ProxyAuth, "legacy.test", 8080, "user")
                });
            Assert.Equal(1, count);
            var savedText = await File.ReadAllTextAsync(Path.Combine(options.StateDirectory, "settings.json"));
            Assert.DoesNotContain("LegacyPlaintext-123", savedText);
            Assert.Single(await creds.ListMetadataAsync(CredentialScope.ProxyAuth));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void ShellCaptureHandoff_RoutesBrowserCookiesToRamOnlyStore_NeverPersistsToDownloadsJsonOrLogs()
    {
        var root = NewRoot();
        try
        {
            var headers = new EphemeralSessionHeaderStore();
            var handoff = new BrowserHeaderSanitizerAndHandoff(headers);
            var filtered = handoff.Sanitize(Guid.NewGuid(), new Uri("https://cdn.test/a.bin"),
                new Dictionary<string, string>
                {
                    ["Cookie"] = "sid=E2E-SECRET-999", ["User-Agent"] = "Gannet", ["X-Junk"] = "drop"
                });
            Assert.True(filtered.HasSessionCookieInRam);
            Assert.Equal(1, headers.ActiveEntryCount);
            var json = JsonSerializer.Serialize(filtered);
            Assert.DoesNotContain("E2E-SECRET-999", json);
            Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            headers.PurgeAll();
            Assert.Equal(0, headers.ActiveEntryCount);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void ShellErrorPresenter_ClassifiesAll15ErrorScenarios_WithPlainEnglishAndZeroBannedJargon()
    {
        var localization = new LocalizationService();
        foreach (var code in Enum.GetValues<GannetErrorCode>().Take(15))
        {
            var presentation = ShellErrorPresenter.Present(errorCode: code.ToString(), localization: localization);
            Assert.False(string.IsNullOrWhiteSpace(presentation.Title));
            Assert.False(string.IsNullOrWhiteSpace(presentation.Message));
            Assert.False(string.IsNullOrWhiteSpace(presentation.ActionLabel));
            Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(presentation.Message));
            Assert.True(Pseudolocalizer.Pseudolocalize(presentation.Message).Length >= presentation.Message.Length * 1.4);
        }
        var classified = ShellErrorPresenter.Present(new HttpRequestException("socket failure"), HttpStatusCode.Forbidden);
        Assert.Equal("This link can't be opened", classified.Title);
    }

    [Fact]
    public async Task ShellSettingsBridge_ClampsAdversarialLimitsAndPersistsAtomically()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var service = new JsonSettingsService(store);
            var adversarial = AppSettingsModel.Default with
            {
                Downloads = AppSettingsModel.Default.Downloads with { MaxConcurrentDownloads = 999, MaxSegmentsPerDownload = 100 },
                Advanced = AppSettingsModel.Default.Advanced with
                {
                    GrabberRequestsPerSecond = 50, PeriodicSyncMinutes = 1,
                    MaxLogBytes = 999 * 1024 * 1024, MinFreeDiskFloorBytes = 999 * 1024 * 1024
                }
            };
            var saved = await ShellSettingsBridge.SaveAsync(service, adversarial);
            Assert.Equal(10, saved.Settings.Downloads.MaxConcurrentDownloads);
            Assert.Equal(16, saved.Settings.Downloads.MaxSegmentsPerDownload);
            Assert.Equal(4, saved.Settings.Advanced.GrabberRequestsPerSecond);
            Assert.Equal(5, saved.Settings.Advanced.PeriodicSyncMinutes);
            Assert.Equal(52_428_800, saved.Settings.Advanced.MaxLogBytes);
            Assert.Equal(209_715_200, saved.Settings.Advanced.MinFreeDiskFloorBytes);
            Assert.NotEmpty(saved.Notices);
            var loaded = await ShellSettingsBridge.LoadAsync(service);
            Assert.Equal(10, loaded.Settings.Downloads.MaxConcurrentDownloads);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ShellCategoriesBridge_MatchesBuiltInCompoundExtensionsAndMimeFallback()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var matcher = new CategoryMatcher(new JsonCategoryRepository(store));
            await matcher.InitializeAsync();
            Assert.Equal(WellKnownCategoryIds.Compressed,
                ShellCategoriesBridge.MatchDestination(matcher, "archive.tar.gz").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Music,
                ShellCategoriesBridge.MatchDestination(matcher, "song.mp3").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Video,
                ShellCategoriesBridge.MatchDestination(matcher, "unknown.bin", "video/mp4").CategoryId);
            Assert.Equal(WellKnownCategoryIds.General,
                ShellCategoriesBridge.MatchDestination(matcher, "unknown.zzz").CategoryId);
            Assert.StartsWith(root, ShellCategoriesBridge.SafeFolder(matcher, "Documents", root));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ShellDiagnosticsAndSelfRepair_ExportsSecretFreeZipAndPreservesCompletedDownloads()
    {
        var root = NewRoot();
        try
        {
            var logger = new RedactedRollingFileLogger(Path.Combine(root, "logs"));
            await ShellDiagnosticsBridge.WriteAsync(logger, "Cookie: sid=SECRET-DIAG-999 token=SUPERSECRET");
            var logs = await ShellDiagnosticsBridge.ReadRecentAsync(logger);
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            var report = new SystemDiagnosticReport(HealthCheckSeverity.Healthy,
                new[] { new DiagnosticCheckResult("Paths", HealthCheckSeverity.Healthy, "Storage locations are safe.") },
                DateTimeOffset.UtcNow);
            var exported = await ShellDiagnosticsBridge.ExportAsync(
                new DiagnosticsBundleExporter(), Path.Combine(root, "bundle"), report, logs);
            Assert.True(exported.IsSuccess, exported.Reason);
            using var zip = System.IO.Compression.ZipFile.OpenRead(exported.BundlePath!);
            var text = string.Join("\n", zip.Entries.Select(e =>
            {
                using var reader = new StreamReader(e.Open());
                return reader.ReadToEnd();
            }));
            Assert.DoesNotContain("SECRET-DIAG-999", text);
            Assert.DoesNotContain("SUPERSECRET", text);

            var important = Path.Combine(root, "user-file.pdf");
            var original = Enumerable.Range(0, 128).Select(i => (byte)i).ToArray();
            await File.WriteAllBytesAsync(important, original);
            var upgrade = new UpgradeTransactionManager(options, store);
            var recovery = new RecoveryCoordinator(options, store, new SchemaMigrator(options, store),
                new CheckpointJournal(options));
            var repair = new SelfRepairService(store, recovery, upgrade, Path.Combine(root, "state"));
            var repaired = await repair.RunSelfRepairAsync();
            Assert.True(repaired.IsSuccess, repaired.Reason);
            Assert.Equal(original, await File.ReadAllBytesAsync(important));
            await logger.DisposeAsync();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void ShellLocalization_AppliesRtlFlowDirectionForArabicAndPseudolocale_AndFormatsCultureAwareMetrics()
    {
        var localization = new LocalizationService();
        localization.SetCulture("en-US");
        Assert.False(localization.IsRightToLeft);
        localization.SetCulture("ar-SA");
        Assert.True(localization.IsRightToLeft);
        localization.SetCulture("qps-plocm");
        Assert.True(localization.IsRightToLeft);

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var element = new Border();
                ShellLocalizationBridge.ApplyFlowDirection(element, localization);
                Assert.Equal(System.Windows.FlowDirection.RightToLeft, element.FlowDirection);
                localization.SetCulture("en-US");
                ShellLocalizationBridge.ApplyFlowDirection(element, localization);
                Assert.Equal(System.Windows.FlowDirection.LeftToRight, element.FlowDirection);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);

        var formatting = new CultureFormattingService();
        Assert.Equal("1.50 GiB", ShellLocalizationBridge.FormatSize(formatting, 1_610_612_736, localization));
    }

    [Fact]
    public void ShellRecoveryBanner_SurfacesCalmNoticeOnUncleanShutdown_AndStaysHiddenOnCleanBoot()
    {
        Assert.Null(ShellRecoveryBanner.Describe(RecoveryReport.Empty()));
        var unclean = new RecoveryReport
        {
            WasUncleanShutdown = true,
            InterruptedDownloadsPausedCount = 3
        };
        var notice = ShellRecoveryBanner.Describe(unclean);
        Assert.NotNull(notice);
        Assert.Contains("paused 3 interrupted downloads safely", notice!, StringComparison.Ordinal);
        Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(notice));
    }
}
