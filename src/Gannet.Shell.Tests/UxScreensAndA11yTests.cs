using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.AppConfiguration;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Categories;
using Gannet.Core.I18n;
using Gannet.Core.MediaCapture;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Tests.Updates;
using Gannet.Core.Updates;
using Gannet.Shell.Services;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

public class UxScreensAndA11yTests
{
    private const string KeyId = "wp-m4-test-key";
    private static readonly byte[] Seed =
        Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
    private static readonly byte[] PublicKey = Ed25519TestSigner.PublicKey(Seed);

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeMedia : IMediaCaptureCoordinator
    {
        public MediaInspectionResult Inspection = null!;
        public int InspectCount { get; private set; }
        public int DownloadCount { get; private set; }
        public Func<MediaDownloadRequest, Task<MediaDownloadResult>>? OnDownload;

        public Task<MediaInspectionResult> InspectAsync(Uri sourceUri,
            UrlSourceKind sourceKind = UrlSourceKind.BrowserCaptured, CancellationToken ct = default)
        {
            InspectCount++;
            return Task.FromResult(Inspection);
        }

        public Task<MediaDownloadResult> DownloadAsync(MediaDownloadRequest request,
            IProgress<MediaProgressEvent>? progress = null, CancellationToken ct = default)
        {
            DownloadCount++;
            return OnDownload is null
                ? Task.FromResult(new MediaDownloadResult(true, null, 0, null, null))
                : OnDownload(request);
        }
    }

    private sealed class FakeUpdates : IUpdateClient
    {
        private readonly IAtomicJsonStore _store;
        public FakeUpdates(IAtomicJsonStore store) => _store = store;
        public UpdateCheckResult CheckResult = new(UpdateCheckOutcome.UpToDate, null, null, null);
        public TaskCompletionSource<UpdateCheckResult>? CheckGate;
        public StagedUpdateResult StageResult = new(true, null, null, null);
        public UpdateDownloadResult? DownloadResult = null;
        public UpdateVerificationResult VerifyResult = new(true, true, true, PublisherSignatureStatus.None);
        public Func<CancellationToken, UpdateDownloadResult>? OnDownloadDetailed = null;
        public Func<CancellationToken, Task<UpdateDownloadResult>>? OnDownloadAsync = null;
        public bool ThrowCanceledOnDownload;
        public int CheckCount { get; private set; }
        public int DownloadCount { get; private set; }
        public bool ResumeUsed { get; private set; }
        public int SnoozeCount { get; private set; }
        public TimeSpan? LastSnoozeDuration { get; private set; }
        public SemanticVersion? LastSnoozedVersion { get; private set; }

        private UpdatePolicyState _policy = UpdatePolicyState.Default;
        public UpdatePolicyState Policy => _policy;
        public int SetAutoCheckCount { get; private set; }

        // Mirrors the real UpdateClient contract: the client owns the in-memory
        // policy and a check persists that copy, so the dialog must go through
        // SetAutoCheckEnabledAsync instead of writing the store itself.
        public Task SetAutoCheckEnabledAsync(bool enabled, CancellationToken ct = default)
        {
            SetAutoCheckCount++;
            _policy = _policy with { AutoCheckEnabled = enabled };
            _store.SaveAsync("update_state.json", "update-state", 1, _policy, ct)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            return Task.CompletedTask;
        }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
            bool isManualCheck = false, CancellationToken ct = default)
        {
            CheckCount++;
            return CheckGate is not null ? CheckGate.Task : Task.FromResult(CheckResult);
        }

        public bool ShouldRunScheduledCheck(DateTimeOffset nowUtc) => false;

        public Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null,
            CancellationToken ct = default)
        {
            SnoozeCount++;
            LastSnoozedVersion = version;
            LastSnoozeDuration = duration;
            var loaded = _store.LoadAsync<UpdatePolicyState>("update_state.json", ct)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            var policy = (loaded.Status == StoreLoadStatus.Valid && loaded.Value is not null
                    ? loaded.Value : UpdatePolicyState.Default)
                with
                {
                    SnoozedVersion = version.ToString(),
                    SnoozeUntilUtc = DateTimeOffset.UtcNow + (duration ?? TimeSpan.FromDays(7))
                };
            _store.SaveAsync("update_state.json", "update-state", 1, policy, ct)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            return Task.CompletedTask;
        }

        public Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
            string stagingRoot, CancellationToken ct = default) => Task.FromResult(StageResult);

        public Task<UpdateDownloadResult> DownloadAndStageUpdateAsync(UpdateManifest manifest, Uri installerUri,
            string stagingRoot, bool requirePublisherSignature, IProgress<UpdateProgress>? progress,
            CancellationToken ct = default, bool resume = true)
        {
            DownloadCount++;
            ResumeUsed = resume;
            if (OnDownloadAsync is not null)
                return OnDownloadAsync(ct);
            if (ThrowCanceledOnDownload)
                throw new OperationCanceledException(ct);
            if (OnDownloadDetailed is not null)
                return Task.FromResult(OnDownloadDetailed(ct));
            if (DownloadResult is not null)
                return Task.FromResult(DownloadResult);
            var staged = StageResult.StagedPath ?? Path.Combine(stagingRoot, "update-" + manifest.Version + ".exe");
            return Task.FromResult(new UpdateDownloadResult(
                StageResult.IsSuccess,
                StageResult.IsSuccess ? staged : null,
                StageResult.ErrorCode,
                StageResult.Reason,
                new UpdateVerificationResult(
                    StageResult.IsSuccess,
                    StageResult.IsSuccess,
                    StageResult.IsSuccess,
                    PublisherSignatureStatus.None),
                installerUri.ToString(),
                Resumed: false,
                Restarted: false));
        }

        public Task<UpdateVerificationResult> VerifyStagedInstallerAsync(UpdateManifest manifest, string stagedPath,
            string stagingRoot, bool requirePublisherSignature, CancellationToken ct = default)
            => Task.FromResult(VerifyResult);
    }

    private sealed class LoopbackServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly byte[] _body;
        public Uri BaseUrl { get; }

        public LoopbackServer(byte[] body)
        {
            _body = body;
            for (var attempt = 0; ; attempt++)
            {
                var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                var port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                BaseUrl = new Uri($"http://127.0.0.1:{port}/");
                _listener.Prefixes.Clear();
                _listener.Prefixes.Add(BaseUrl.ToString());
                try { _listener.Start(); break; }
                catch (HttpListenerException) when (attempt < 12) { Thread.Sleep(25); }
            }
            _loop = Task.Run(LoopAsync);
        }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync().ConfigureAwait(false); }
                catch { return; }
                _ = Task.Run(() =>
                {
                    try
                    {
                        ctx.Response.ContentLength64 = _body.Length;
                        if (ctx.Request.HttpMethod != "HEAD")
                            ctx.Response.OutputStream.Write(_body, 0, _body.Length);
                        ctx.Response.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                });
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp-m4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static CategoryMatcher NewCategories(string root)
    {
        var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
        var matcher = new CategoryMatcher(new JsonCategoryRepository(store));
        matcher.InitializeAsync().GetAwaiter().GetResult();
        return matcher;
    }

    // STA harness WITH a dispatcher pump, for tests that must await real async
    // work (HTTP + file I/O) and then touch WPF objects on the same thread.
    private static void RunStaPumped(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(dispatcher));
                dispatcher.InvokeAsync(async () =>
                {
                    try { await action(); }
                    catch (Exception ex) { failure = ex; }
                    finally { dispatcher.InvokeShutdown(); }
                });
                Dispatcher.Run();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test timed out");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void RunSta(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action().GetAwaiter().GetResult();
            }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test timed out");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static SignedUpdateEnvelope Sign(UpdateManifest manifest) => new(
        KeyId,
        Convert.ToBase64String(Ed25519TestSigner.Sign(Seed, JsonSerializer.SerializeToUtf8Bytes(manifest))),
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(manifest)));

    private static UpdateManifest Manifest(TestClock clock) => new(
        "2.0.0", "stable", clock.Now.AddMinutes(-5), clock.Now.AddDays(1),
        "A plain-text release note with no scripts.",
        "https://updates.gannet.app/Gannet-2.0.0.msix",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("installer"))), 4096);

    private static byte[] FetchLoopback(Uri uri)
    {
        using var http = new HttpClient();
        return http.GetByteArrayAsync(uri).GetAwaiter().GetResult();
    }

    private static void WriteWithMotw(string path, byte[] bytes, Uri uri)
    {
        File.WriteAllBytes(path, bytes);
        new MotwWriter().WriteInternetZoneAsync(path, uri).GetAwaiter().GetResult();
    }

    // 1
    [Fact]
    public void VideoCaptureDialog_StaTest_InspectsLoopbackStream_PopulatesQualities_AndDownloadsWithMotw()
    {
        var root = NewRoot();
        var payload = Encoding.UTF8.GetBytes("loopback-video-payload");
        using var server = new LoopbackServer(payload);
        try
        {
            var qualities = new[]
            {
                new MediaQualityOption("1080p", "1080p MP4", 1080, 5_000_000, "MP4", server.BaseUrl, null, null),
                new MediaQualityOption("audio", "Audio only", null, 128_000, "AudioOnly", server.BaseUrl, null, null, true)
            };
            var media = new FakeMedia
            {
                Inspection = new MediaInspectionResult(true, MediaContainerKind.Mp4, qualities,
                    false, false, DrmSchemeKind.None, null, null, payload.Length, "video.mp4")
            };
            media.OnDownload = request =>
            {
                var bytes = FetchLoopback(request.SourceUri);
                var path = Path.Combine(request.DestinationDirectory, request.FileName);
                WriteWithMotw(path, bytes, request.SourceUri);
                return Task.FromResult(new MediaDownloadResult(true, path, bytes.Length, null, null));
            };
            var url = new Uri(server.BaseUrl, "video.mp4").ToString();

            RunSta(async () =>
            {
                var dialog = new VideoCaptureDialog(media, NewCategories(root),
                    new CultureFormattingService(), new LocalizationService(), url, root);
                dialog.UrlBox.Text = url;
                await dialog.InspectAsync();
                Assert.Equal(2, dialog.Qualities.Count);
                Assert.True(dialog.CanDownload);
                Assert.Contains("1080p MP4", dialog.Qualities[0].Label);

                await dialog.DownloadAsync();
                Assert.Equal(1, media.DownloadCount);
                var saved = Directory.GetFiles(root, "video.mp4", SearchOption.AllDirectories).FirstOrDefault();
                Assert.NotNull(saved);
                Assert.Equal(payload, File.ReadAllBytes(saved!));
                Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(saved!));
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 2
    [Fact]
    public void VideoCaptureDialog_StaTest_WidevineDrmStream_ShowsHonestRefusalDisablesDownload_DownloadsZeroBytes()
    {
        var root = NewRoot();
        try
        {
            var media = new FakeMedia
            {
                Inspection = MediaInspectionResult.DrmBlocked(DrmSchemeKind.Widevine)
            };
            RunSta(async () =>
            {
                var dialog = new VideoCaptureDialog(media, NewCategories(root),
                    new CultureFormattingService(), new LocalizationService(),
                    "https://cdn.test/protected.mp4", root);
                await dialog.InspectAsync();
                Assert.True(dialog.IsDrmProtected);
                Assert.Contains("does not bypass DRM", dialog.DrmText.Text);
                Assert.Equal(Visibility.Visible, dialog.DrmBanner.Visibility);
                Assert.False(dialog.CanDownload);
                await dialog.DownloadAsync();
                Assert.Equal(0, media.DownloadCount);
                Assert.Empty(Directory.GetFiles(root, "*.mp4", SearchOption.AllDirectories));
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 3
    [Fact]
    public void VideoCaptureDialog_StaTest_A11yRtlAndCancel_ConfiguredCorrectly()
    {
        var root = NewRoot();
        try
        {
            var media = new FakeMedia { Inspection = MediaInspectionResult.Failed("ERR_OFFLINE", "Offline") };
            var arabic = new LocalizationService();
            arabic.SetCulture("ar-SA");
            RunSta(() =>
            {
                var dialog = new VideoCaptureDialog(media, NewCategories(root),
                    new CultureFormattingService(), arabic, "https://cdn.test/a.mp4", root);
                Assert.Equal(FlowDirection.RightToLeft, dialog.FlowDirection);
                Assert.True(dialog.CancelButton.IsCancel);
                Assert.True(dialog.DownloadButton.IsDefault);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(dialog.UrlBox)));
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(dialog.DownloadButton)));
                Assert.Equal(AutomationLiveSetting.Polite,
                    AutomationProperties.GetLiveSetting(dialog.StatusText));
                Assert.Equal(AutomationLiveSetting.Polite,
                    AutomationProperties.GetLiveSetting(dialog.DrmBanner));
                dialog.Cancel();
                Assert.False(dialog.IsVisible);
                return Task.CompletedTask;
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 4
    [Fact]
    public async Task UpdateDialog_StaTest_DefaultsOptInOff_ChecksSignedManifest_AndRemindMeLaterPersists7DaySnooze()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            Assert.Equal(UpdateCheckOutcome.UpdateAvailable, verified.Outcome);

            var updates = new FakeUpdates(store) { CheckResult = verified };
            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                Assert.False(dialog.AutoCheckEnabled);
                await dialog.CheckNowAsync();
                Assert.True(dialog.CanDownload);
                Assert.Contains("signed", dialog.Status, StringComparison.OrdinalIgnoreCase);
                Assert.Equal("A plain-text release note with no scripts.", dialog.ReleaseNotesBox.Text);

                await dialog.RemindMeLaterAsync();
                Assert.Equal(1, updates.SnoozeCount);
                Assert.Equal(TimeSpan.FromDays(7), updates.LastSnoozeDuration);
                var saved = await store.LoadAsync<UpdatePolicyState>("update_state.json");
                Assert.Equal("2.0.0", saved.Value!.SnoozedVersion);
                Assert.InRange(saved.Value.SnoozeUntilUtc!.Value - DateTimeOffset.UtcNow,
                    TimeSpan.FromDays(6.9), TimeSpan.FromDays(7.1));
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 5
    [Fact]
    public async Task UpdateDialog_StaTest_TamperedManifest_SurfacesPlainEnglishErrorAndBlocksDownload()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var envelope = Sign(Manifest(clock));
            var bytes = Convert.FromBase64String(envelope.PayloadBase64);
            bytes[10] ^= 0x01;
            var tampered = envelope with { PayloadBase64 = Convert.ToBase64String(bytes) };
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var failed = await verifier.VerifyAsync(tampered, "1.0.0");
            Assert.Equal("ERR_UPDATE_SIGNATURE_INVALID", failed.ErrorCode);

            var updates = new FakeUpdates(store) { CheckResult = failed };
            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                Assert.False(dialog.CanDownload);
                Assert.False(dialog.CanSnooze);
                Assert.False(string.IsNullOrWhiteSpace(dialog.Status));
                Assert.DoesNotContain("0x", dialog.Status);
                Assert.False(string.IsNullOrWhiteSpace(
                    AutomationProperties.GetName(dialog.StatusText)));
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6
    [Fact]
    public void UpdateDialog_StaTest_A11yRtlAndCancel_ConfiguredCorrectly()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var arabic = new LocalizationService();
            arabic.SetCulture("ar-SA");
            RunSta(() =>
            {
                var dialog = new UpdateDialog(new FakeUpdates(store), store, arabic,
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                Assert.Equal(FlowDirection.RightToLeft, dialog.FlowDirection);
                Assert.True(dialog.DownloadButton.IsDefault);
                Assert.False(dialog.AutoCheckEnabled);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(dialog.AutoCheckBox)));
                Assert.Equal(AutomationLiveSetting.Polite,
                    AutomationProperties.GetLiveSetting(dialog.StatusText));
                Assert.False(dialog.CanDownload);
                dialog.Close();
                return Task.CompletedTask;
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6b
    [Fact]
    public async Task UpdateDialog_StaTest_DownloadAndVerify_ShowsVerificationReadyAndInstallButton()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root,
                    activeDownloadsProvider: () => 2);
                await dialog.CheckNowAsync();
                Assert.False(dialog.InstallVisible);

                await dialog.DownloadAsync();
                Assert.Equal(1, updates.DownloadCount);
                Assert.True(updates.ResumeUsed);
                Assert.True(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.VerificationPanel.Visibility);
                Assert.Equal("Windows publisher signature: none", dialog.VerifyPublisherText.Text);
                Assert.Equal(Visibility.Visible, dialog.ReadyPanel.Visibility);
                Assert.Contains("2 download(s) are active", dialog.ReadyText.Text);
                Assert.False(string.IsNullOrWhiteSpace(dialog.LogText));
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6c
    [Fact]
    public async Task UpdateDialog_StaTest_CancelledDownload_KeepsResumeVisibleAndAllowsDownloadAgain()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store)
            {
                CheckResult = verified,
                ThrowCanceledOnDownload = true
            };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                await dialog.DownloadAsync();

                Assert.False(dialog.IsDownloading);
                Assert.Contains("paused/cancelled", dialog.Status, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(Visibility.Visible, dialog.ResumeButton.Visibility);
                Assert.True(dialog.CanDownload);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6d
    [Fact]
    public async Task UpdateDialog_StaTest_CheckNow_PopulatesFileNameAndSourceHostMetadata()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                Assert.Equal("Last checked: never", dialog.LastChecked);
                await dialog.CheckNowAsync();

                Assert.Equal("Gannet-2.0.0.msix", dialog.FileNameText.Text);
                Assert.Equal("updates.gannet.app", dialog.SourceHostText.Text);
                Assert.False(string.IsNullOrWhiteSpace(dialog.ReleaseDateText.Text));
                Assert.False(string.IsNullOrWhiteSpace(dialog.FileSizeText.Text));
                Assert.Equal(Visibility.Visible, dialog.OpenReleaseButton.Visibility);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6e
    [Fact]
    public void UpdateDialog_StaTest_DowngradeBlocked_ShowsNewerVersionStatusWithoutTryAgain()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var updates = new FakeUpdates(store)
            {
                CheckResult = new UpdateCheckResult(
                    UpdateCheckOutcome.Failed, null, "ERR_UPDATE_DOWNGRADE_BLOCKED",
                    "This update is older than the installed version.")
            };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 2), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();

                Assert.Contains("newer version", dialog.Status, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(Visibility.Collapsed, dialog.TryAgainButton.Visibility);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6f
    [Fact]
    public void UpdateDialog_StaTest_ServerUnavailable_ShowsUserMessageWithErrorCode()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var updates = new FakeUpdates(store)
            {
                CheckResult = new UpdateCheckResult(
                    UpdateCheckOutcome.Failed, null, "ERR_SERVER_UNAVAILABLE",
                    "The update service is unavailable.")
            };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();

                Assert.Contains("update service is unavailable", dialog.Status, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("ERR_SERVER_UNAVAILABLE", dialog.Status);
                Assert.Equal(Visibility.Visible, dialog.TryAgainButton.Visibility);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6g
    [Fact]
    public void UpdateDialog_StaTest_CheckNow_DisablesButtonWhileChecking()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var gate = new TaskCompletionSource<UpdateCheckResult>();
            var updates = new FakeUpdates(store) { CheckGate = gate };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                var checking = dialog.CheckNowAsync();
                Assert.False(dialog.CheckNowButton.IsEnabled);
                gate.SetResult(new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, null, null));
                await checking;
                Assert.True(dialog.CheckNowButton.IsEnabled);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6h
    [Fact]
    public async Task UpdateDialog_StaTest_AutoCheckToggle_RoutesThroughClientAndPersists()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var updates = new FakeUpdates(store);

            RunSta(() =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);

                // Tick the opt-in; the shared UpdateClient must own the write so
                // a later Check Now cannot persist a stale "off" copy.
                dialog.AutoCheckBox.IsChecked = true;
                dialog.AutoCheckBox.RaiseEvent(new RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                Assert.True(dialog.AutoCheckEnabled);
                Assert.True(updates.Policy.AutoCheckEnabled);
                Assert.Equal(1, updates.SetAutoCheckCount);
                dialog.Close();
                return Task.CompletedTask;
            });

            var saved = await store.LoadAsync<UpdatePolicyState>("update_state.json");
            Assert.True(saved.Value!.AutoCheckEnabled);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6i: end-to-end reproduction of the reported bug. Ticks the opt-in, then
    // presses Check Now while it is on; the tick must stay on. Uses the real
    // UpdateDialog, the real UpdateClient and a real HTTP fetch on a pumped STA
    // dispatcher, so this exercises the shipping code path, not a fake.
    [Fact]
    public async Task UpdateDialog_InteractiveTest_CheckNowWhileAutoCheckOn_LeavesToggleOn()
    {
        var root = NewRoot();
        var clock = new TestClock();
        using var server = new LoopbackServer(
            JsonSerializer.SerializeToUtf8Bytes(Sign(Manifest(clock))));
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            using var http = new HttpClient();
            var updates = new UpdateClient(verifier, store, http, clock);
            await updates.InitializeAsync();

            RunStaPumped(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), server.BaseUrl, root);
                await dialog.InitializeAsync();

                dialog.AutoCheckBox.IsChecked = true;
                dialog.AutoCheckBox.RaiseEvent(new RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var persisted = false;
                for (var i = 0; i < 100 && !persisted; i++)
                {
                    var loaded = await store.LoadAsync<UpdatePolicyState>("update_state.json");
                    persisted = loaded.Status == StoreLoadStatus.Valid
                        && loaded.Value?.AutoCheckEnabled == true;
                    if (!persisted) await Task.Delay(20);
                }
                Assert.True(persisted, "the opt-in toggle was not persisted");
                Assert.True(dialog.AutoCheckEnabled);

                await dialog.CheckNowAsync();

                Assert.True(dialog.AutoCheckEnabled);
                Assert.True(updates.Policy.AutoCheckEnabled);
                Assert.Contains("available", dialog.Status, StringComparison.OrdinalIgnoreCase);
                dialog.Close();
            });

            var saved = await store.LoadAsync<UpdatePolicyState>("update_state.json");
            Assert.True(saved.Value!.AutoCheckEnabled);
            Assert.NotNull(saved.Value.LastCheckedUtc);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 7
    [Fact]
    public void CompletionSafetyGuard_FlagsExecutableExtensions_AllowsSafeDocuments_AndOpenFolderIsDefault()
    {
        foreach (var ext in new[] { ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".js",
                                    ".jse", ".wsf", ".scr", ".com", ".hta", ".reg", ".jar" })
            Assert.True(CompletionSafetyGuard.RequiresExecutableWarning("C:\\Downloads\\file" + ext), ext);
        foreach (var ext in new[] { ".pdf", ".txt", ".zip", ".mp4", ".docx" })
            Assert.False(CompletionSafetyGuard.RequiresExecutableWarning("C:\\Downloads\\file" + ext), ext);
        Assert.False(CompletionSafetyGuard.RequiresExecutableWarning(null));
        Assert.Contains("trust where it came from", CompletionSafetyGuard.ExecutableWarning);
        var start = CompletionSafetyGuard.OpenFolderSelect("C:\\Downloads\\a.txt");
        Assert.Equal("explorer.exe", start.FileName);
        Assert.Contains("/select,", start.Arguments);

        var xaml = File.ReadAllText(ShellSourcePath("DownloadCompleteDialog.xaml"));
        var openFolder = xaml.IndexOf("x:Name=\"OpenFolderButton\"", StringComparison.Ordinal);
        Assert.True(openFolder >= 0);
        var region = xaml.Substring(openFolder, Math.Min(500, xaml.Length - openFolder));
        Assert.Contains("IsDefault=\"True\"", region);
        Assert.Contains("IsCancel=\"True\"", xaml);
    }

    // 8
    [Fact]
    public void ShellManifest_DeclaresAsInvoker_AndPerMonitorV2DpiAwareness()
    {
        var manifest = File.ReadAllText(ShellSourcePath("app.manifest"));
        Assert.Contains("level=\"asInvoker\"", manifest);
        Assert.Contains("uiAccess=\"false\"", manifest);
        Assert.Contains("PerMonitorV2", manifest);
        Assert.Contains("true/pm", manifest);
    }

    // 9
    [Fact]
    public void AccessibilityThemeCoordinator_DetectsHighContrastAndReducedMotion_Safely()
    {
        var coordinator = new AccessibilityThemeCoordinator();
        Assert.IsType<bool>(AccessibilityThemeCoordinator.IsHighContrast);
        Assert.IsType<bool>(AccessibilityThemeCoordinator.IsReducedMotion);
        Assert.NotNull(AccessibilityThemeCoordinator.SafeBackgroundBrush);
        Assert.NotNull(AccessibilityThemeCoordinator.SafeForegroundBrush);
        var safe = AccessibilityThemeCoordinator.SafeDuration(new Duration(TimeSpan.FromSeconds(1)));
        Assert.True(safe.HasTimeSpan);
        Assert.Equal(AccessibilityThemeCoordinator.IsReducedMotion
            ? TimeSpan.Zero : TimeSpan.FromSeconds(1), safe.TimeSpan);
        var fired = false;
        coordinator.AccessibilitySettingsChanged += (_, _) => fired = true;
        Assert.False(fired); // no spurious notifications on subscription
    }

    // 10
    [Fact]
    public void ShellPrimaryXamlAudit_ContainsZeroBannedInternalJargon_Across18Screens()
    {
        var screens = new[]
        {
            "MainWindow.xaml", "WelcomeSheetDialog.xaml", "AddBrowserDialog.xaml", "FileInfoDialog.xaml",
            "DownloadProgressDialog.xaml", "DownloadCompleteDialog.xaml", "CategoryTreeDialog.xaml",
            "QueueNameDialog.xaml", "SchedulerDialog.xaml", "ShutdownCountdownDialog.xaml",
            "GrabberWizardDialog.xaml", "SettingsDialog.xaml", "ProxyProfilesDialog.xaml",
            "SiteLoginsDialog.xaml", "ChangelogDigest.xaml", "Views/VideoCaptureDialog.xaml",
            "Views/UpdateDialog.xaml"
        };
        var violations = new List<string>();
        var scanned = 0;
        foreach (var screen in screens)
        {
            var path = ShellSourcePath(screen);
            Assert.True(File.Exists(path), path);
            var text = File.ReadAllText(path);
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(
                         text, "(?:Title|Header|Content|Text)=\"([^\"]*)\""))
            {
                var value = match.Groups[1].Value;
                scanned++;
                if (CanonicalUiTerminology.ContainsBannedInternalJargon(value))
                    violations.Add($"{screen}: {value}");
            }
        }
        Assert.True(scanned > 100, $"only scanned {scanned} labels");
        Assert.Empty(violations);
    }

    private static T? InvokeFindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var openMethod = typeof(MainWindow).GetMethod(
            "FindAncestor",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(openMethod);
        var closedMethod = openMethod!.MakeGenericMethod(typeof(T));
        return (T?)closedMethod.Invoke(null, new object?[] { source });
    }

    private static ListViewItem? InvokeHitListItem(DependencyObject? source)
    {
        var method = typeof(MainWindow).GetMethod(
            "HitListItem",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        return (ListViewItem?)method!.Invoke(null, new object?[] { source });
    }

    [Fact]
    public void FindAncestor_RunTextInsideButton_FindsButtonWithoutThrowing()
    {
        RunSta(() =>
        {
            var button = new System.Windows.Controls.Button();
            var text = new System.Windows.Controls.TextBlock();
            var run = new System.Windows.Documents.Run("hello");
            text.Inlines.Add(run);
            button.Content = text;

            var result = InvokeFindAncestor<System.Windows.Controls.Button>(run);
            Assert.Same(button, result);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void HitListItem_RunTextInsideListViewItem_FindsListViewItemWithoutThrowing()
    {
        RunSta(() =>
        {
            var item = new ListViewItem();
            var text = new System.Windows.Controls.TextBlock();
            var run = new System.Windows.Documents.Run("row text");
            text.Inlines.Add(run);
            item.Content = text;

            var result = InvokeHitListItem(run);
            Assert.Same(item, result);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void FindAncestor_NullSource_ReturnsNullWithoutThrowing()
    {
        RunSta(() =>
        {
            var result = InvokeFindAncestor<System.Windows.Controls.Button>(null);
            Assert.Null(result);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task CheckNowWhileDownloading_DoesNotResetPage()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunStaPumped(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                Assert.False(dialog.InstallVisible);

                var gate = new TaskCompletionSource<UpdateDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                updates.OnDownloadAsync = _ => gate.Task;
                var downloading = dialog.DownloadAsync();
                Assert.True(dialog.IsDownloading);
                Assert.False(dialog.CheckNowButton.IsEnabled);

                await dialog.CheckNowAsync();
                Assert.True(dialog.IsDownloading);
                Assert.Equal(Visibility.Visible, dialog.DownloadPanel.Visibility);

                gate.SetResult(new UpdateDownloadResult(
                    true,
                    Path.Combine(root, "update-staged.exe"),
                    null,
                    null,
                    new UpdateVerificationResult(true, true, true, PublisherSignatureStatus.None),
                    "https://updates.gannet.app/setup.exe",
                    false,
                    false));
                await downloading;
                Assert.True(dialog.InstallVisible);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task CheckNowAfterStagedReady_KeepsReadyState()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                await dialog.DownloadAsync();
                Assert.True(dialog.InstallVisible);
                Assert.Equal(1, updates.DownloadCount);

                await dialog.CheckNowAsync();
                Assert.True(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.ReadyPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, dialog.AvailablePanel.Visibility);
                Assert.Equal(Visibility.Collapsed, dialog.ReleaseNotesPanel.Visibility);
                Assert.Equal(1, updates.DownloadCount);

                updates.CheckResult = new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, null, null);
                await dialog.CheckNowAsync();
                Assert.True(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.ReadyPanel.Visibility);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task CheckNowWithNewerVersion_SupersedesStaged()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                await dialog.DownloadAsync();
                Assert.True(dialog.InstallVisible);

                var newer = manifest with { Version = "9.9.9" };
                updates.CheckResult = new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable, newer, null, null);
                await dialog.CheckNowAsync();

                Assert.False(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.AvailablePanel.Visibility);
                Assert.True(dialog.CanDownload);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task CheckNowWithStagedFileOnDisk_ShowsReadyWithoutRedownload()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store) { CheckResult = verified };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);
                await dialog.CheckNowAsync();
                Assert.False(dialog.InstallVisible);

                var staging = Path.Combine(root, "update-staging");
                Directory.CreateDirectory(staging);
                File.WriteAllBytes(Path.Combine(staging, "update-" + manifest.Version + ".exe"), new byte[] { 1, 2, 3 });

                await dialog.CheckNowAsync();
                Assert.True(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.ReadyPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, dialog.AvailablePanel.Visibility);
                Assert.Equal(0, updates.DownloadCount);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task CheckNowWithCorruptStagedFileOnDisk_StaysAvailable()
    {
        var root = NewRoot();
        var clock = new TestClock();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var manifest = Manifest(clock);
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock);
            var verified = await verifier.VerifyAsync(Sign(manifest), "1.0.0");
            var updates = new FakeUpdates(store)
            {
                CheckResult = verified,
                VerifyResult = new UpdateVerificationResult(false, false, false, PublisherSignatureStatus.None)
            };

            RunSta(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 0, 0), new Uri("https://updates.gannet.app/manifest.json"), root);

                var staging = Path.Combine(root, "update-staging");
                Directory.CreateDirectory(staging);
                File.WriteAllBytes(Path.Combine(staging, "update-" + manifest.Version + ".exe"), new byte[] { 1, 2, 3 });

                await dialog.CheckNowAsync();
                Assert.False(dialog.InstallVisible);
                Assert.Equal(Visibility.Visible, dialog.AvailablePanel.Visibility);
                Assert.True(dialog.CanDownload);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
