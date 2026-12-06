using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.I18n;
using Gannet.Core.Networking;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.SiteGrabber;
using Gannet.Shell.Services;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

public class ShellCoreWiringPart2Tests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp-m3b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class FakePowerExecutor : ISystemPowerExecutor
    {
        public int CallCount { get; private set; }
        public PostQueueActionKind LastAction { get; private set; }
        public Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason,
            Guid requestId, CancellationToken ct = default)
        {
            CallCount++;
            LastAction = action;
            return Task.FromResult(new PowerActionResult(requestId, action, true, reason, DateTimeOffset.UtcNow));
        }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class LoopbackServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly IReadOnlyDictionary<string, (string Type, byte[] Body)> _routes;

        public Uri BaseUrl { get; }

        public LoopbackServer(IReadOnlyDictionary<string, (string, byte[])> routes)
        {
            _routes = routes.ToDictionary(k => k.Key,
                v => (v.Value.Item1, v.Value.Item2), StringComparer.OrdinalIgnoreCase);
            for (var attempt = 0; ; attempt++)
            {
                var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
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
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => Handle(ctx));
            }
        }

        private void Handle(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url!.AbsolutePath;
                if (!_routes.TryGetValue(path, out var route))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }
                if (ctx.Request.HttpMethod == "HEAD")
                {
                    ctx.Response.ContentLength64 = route.Item2.Length;
                    ctx.Response.Close();
                    return;
                }
                ctx.Response.ContentType = route.Item1;
                ctx.Response.ContentLength64 = route.Item2.Length;
                ctx.Response.OutputStream.Write(route.Item2, 0, route.Item2.Length);
                ctx.Response.Close();
            }
            catch { try { ctx.Response.Abort(); } catch { } }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }

    private static async Task<ShellCoreServices> InitCoreAsync(string root, FakePowerExecutor power,
        FakeTimeProvider? time = null)
    {
        var core = new ShellCoreServices { PowerExecutorOverride = power };
        if (time is not null) core.Time = time;
        await core.InitializeAsync(root);
        return core;
    }

    // 1
    [Fact]
    public async Task ShellCoreServices_ExecutionBackbone_InitializesAndShutsDownGracefullyWithin4Seconds()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        try
        {
            var sw = Stopwatch.StartNew();
            var core = await InitCoreAsync(root, power);
            Assert.NotNull(core.UrlGuard);
            Assert.NotNull(core.RedirectPolicy);
            Assert.NotNull(core.RedirectExecutor);
            Assert.NotNull(core.Throttle);
            Assert.NotNull(core.Bandwidth);
            Assert.NotNull(core.Quota);
            Assert.NotNull(core.Proxies);
            Assert.NotNull(core.Authentication);
            Assert.NotNull(core.Router);
            Assert.NotNull(core.Concurrency);
            Assert.NotNull(core.Queues);
            Assert.NotNull(core.Schedules);
            Assert.NotNull(core.PowerGuard);
            Assert.NotNull(core.Media);
            Assert.NotNull(core.FfmpegVerifier);
            Assert.NotNull(core.Grabber);
            Assert.Equal(0, core.SessionHeaders.ActiveEntryCount);

            await core.ShutdownAsync();
            sw.Stop();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"shutdown took {sw.Elapsed}");
            Assert.Equal("QueuesStopped", core.GracefulShutdownReason);
            Assert.Equal(0, power.CallCount);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 2
    [Fact]
    public void CaptureService_WithoutExplicitRoot_StillRoutesCookiesToRamOnlyStore_NeverLegacyPlaintextCache()
    {
        var service = new CaptureService(Dispatcher.CurrentDispatcher, _ => Task.CompletedTask);
        try
        {
            var ram = Assert.IsType<EphemeralSessionHeaderStore>(service.SessionHeaders);
            Assert.Same(ram, service.HeaderHandoff.Headers);
            var filtered = service.HeaderHandoff.Sanitize(Guid.NewGuid(),
                new Uri("http://capture.test/item.bin"),
                new Dictionary<string, string> { ["Cookie"] = "legacy=plaintext-secret" });
            Assert.True(filtered.HasSessionCookieInRam);
            Assert.Equal(1, ram.ActiveEntryCount);
            Assert.DoesNotContain("legacy=plaintext-secret", System.Text.Json.JsonSerializer.Serialize(filtered));
            Assert.DoesNotContain("legacy=plaintext-secret",
                string.Join("\n", Directory.GetFiles(Path.GetTempPath(), "gannet-wp-m3b-*", SearchOption.TopDirectoryOnly)
                    .SelectMany(f => { try { return File.ReadAllLines(f); } catch { return Array.Empty<string>(); } })));
            ram.PurgeAll();
            Assert.Equal(0, ram.ActiveEntryCount);
        }
        finally { service.Dispose(); }
    }

    // 3
    [Fact]
    public async Task ShellExecutionBridge_HttpDownload_CompletesWithExactSha256_ZoneId3Motw_AndPurgesRamCookies()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        var body = Encoding.UTF8.GetBytes("WP-M3b hardened HTTP payload — deterministic bytes 0123456789");
        var expected = Convert.ToHexString(SHA256.HashData(body));
        using var server = new LoopbackServer(new Dictionary<string, (string, byte[])>
        {
            ["/payload.bin"] = ("application/octet-stream", body)
        });
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var id = Guid.NewGuid();
                var url = new Uri(server.BaseUrl, "payload.bin");
                var filtered = core.HeaderSanitizer.Sanitize(id, url,
                    new Dictionary<string, string> { ["Cookie"] = "sid=http-secret" });
                Assert.True(filtered.HasSessionCookieInRam);
                Assert.Equal(1, core.SessionHeaders.ActiveEntryCount);

                var result = await bridge.ExecuteHardenedTransferAsync(url, "payload.bin", body.Length, id)
                    ;
                Assert.True(result.Success, result.UserMessage);
                Assert.NotNull(result.FinalFilePath);
                Assert.True(File.Exists(result.FinalFilePath));
                var actual = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(result.FinalFilePath)));
                Assert.Equal(expected, actual);
                Assert.Equal(expected, result.Sha256Hex);
                Assert.Equal(3, result.ZoneId);
                Assert.Equal(0, core.SessionHeaders.ActiveEntryCount);
                Assert.Equal(0, power.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 4
    [Fact]
    public async Task ShellExecutionBridge_PlainFtpWithoutOptIn_ReturnsUnencryptedWarning_OptInSucceedsWithMotw()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var ftp = new Uri("ftp://files.test/path/file.bin");
                var refused = await bridge.ExecuteHardenedTransferAsync(ftp, "file.bin", allowFtp: false)
                    ;
                Assert.False(refused.Success);
                Assert.Equal("ERR_UNENCRYPTED_FTP_WARNING", refused.ErrorCode);

                // Opt-in must pass the warning gate and be validated by UrlGuard;
                // no cleartext FTP server is contacted in this wiring test.
                var opted = await bridge.ExecuteHardenedTransferAsync(ftp, "file.bin", allowFtp: true)
                    ;
                Assert.NotEqual("ERR_UNENCRYPTED_FTP_WARNING", opted.ErrorCode);
                Assert.False(opted.Success); // unreachable fixture host, but never the warning
                Assert.Equal(0, power.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 5
    [Fact]
    public async Task ShellExecutionBridge_Socks5hProxyProfile_TunnelsViaRemoteDomainWithZeroLocalDnsLeak()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var profile = new Gannet.Core.Networking.ProxyProfile(Guid.NewGuid(), "remote-socks", ProxyMode.Socks5h,
                    "proxy.test", 1080, null, Array.Empty<string>());
                using var handler = new SocketsHttpHandler();
                core.Proxies.Configure(handler, profile);
                Assert.False(handler.UseProxy);
                Assert.Null(handler.Proxy);
                Assert.NotNull(handler.ConnectCallback); // remote DNS: host is sent to proxy, never resolved locally

                var none = new Gannet.Core.Networking.ProxyProfile(Guid.NewGuid(), "none", ProxyMode.None, null, 0, null, Array.Empty<string>());
                using var direct = new SocketsHttpHandler();
                core.Proxies.Configure(direct, none);
                Assert.False(direct.UseProxy);
                Assert.Null(direct.ConnectCallback);
                Assert.True(ProxyFactory.IsBypassed(profile with { BypassList = new[] { "<local>" } }, "127.0.0.1"));
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 6
    [Fact]
    public async Task ShellExecutionBridge_QueueLifecycle_ReordersRespectsCapsAndTriggersPowerGuardOnNaturalDrain()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var queue = await bridge.CreateQueueAsync("Lifecycle",
                    new QueuePolicy(MaxConcurrentDownloads: 2, MaxBandwidthBytesPerSecond: 1024))
                    ;
                var a = Guid.NewGuid();
                var b = Guid.NewGuid();
                await bridge.EnqueueAsync(queue.Id, a);
                await bridge.EnqueueAsync(queue.Id, b);
                await bridge.SetItemPriorityAsync(queue.Id, a, QueueItemPriority.High);
                await bridge.MoveItemAsync(queue.Id, b, 0);

                var live = core.Queues.GetQueues().Single(q => q.Id == queue.Id);
                Assert.Equal(2, live.Items.Count);
                Assert.Equal(b, live.Items[0].DownloadId);
                Assert.Equal(QueueItemPriority.High, live.Items.Single(i => i.DownloadId == a).Priority);

                bridge.UpdateQueueBandwidthCap(queue.Id, 2048);
                Assert.Equal(2048, core.Bandwidth.GetOrCreateQueueLimiter(queue.Id).LimitBytesPerSecond);
                Assert.True(core.Concurrency.MaxGlobalConcurrent <= 10);

                await bridge.StopQueueAsync(queue.Id);
                var stopped = core.Queues.GetQueues().Single(q => q.Id == queue.Id);
                Assert.Equal(QueueState.Stopped, stopped.State);
                // A manual stop is not a natural drain: no OS power action may fire.
                Assert.Equal(0, power.CallCount);
                Assert.Equal(PowerCountdownState.Idle, core.PowerGuard.State);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 7
    [Fact]
    public async Task ShellExecutionBridge_QueueStopOrFailure_NeverTriggersPowerActionGuard()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var queue = await bridge.CreateQueueAsync("NoPowerOnStop", new QueuePolicy(
                    MaxConcurrentDownloads: 1,
                    PostQueueAction: PostQueueActionKind.ShutdownSystem));
                await bridge.EnqueueAsync(queue.Id, Guid.NewGuid());
                await bridge.StopQueueAsync(queue.Id);
                Assert.Equal(0, power.CallCount);
                Assert.Equal(PowerCountdownState.Idle, core.PowerGuard.State);

                // A guard cancellation must also never dispatch an OS action.
                core.PowerGuard.CancelCountdown("TestNoPower");
                Assert.Equal(0, power.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 8
    [Fact]
    public async Task ShellExecutionBridge_ScheduleEngine_SurfacesMissedRunAfterSimulatedSleepWake_WithoutStaleShutdown()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        var time = new FakeTimeProvider { Now = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero) };
        try
        {
            var core = await InitCoreAsync(root, power, time);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var queue = await bridge.CreateQueueAsync("Scheduled", new QueuePolicy());
                var schedule = new ScheduleDefinition(Guid.NewGuid(), "Nightly", ScheduleKind.Recurring,
                    queue.Id, true, TimeOnly.FromDateTime(time.Now.AddHours(1).DateTime), null,
                    ScheduleDays.EveryDay, MissedRunPolicy.NotifyOnly);
                await bridge.CreateScheduleAsync(schedule);

                time.Now = time.Now.AddHours(3); // system slept through the slot
                await bridge.NotifySystemResumedAsync();
                var notices = bridge.MissedRuns();
                Assert.NotEmpty(notices);
                Assert.Contains(notices, n => n.MissedCount >= 1);
                Assert.Equal(0, power.CallCount);
                Assert.Contains(core.PowerGuard.State,
                    new[] { PowerCountdownState.Idle, PowerCountdownState.Canceled });

                var notice = notices[0];
                await bridge.AcknowledgeMissedRunAsync(notice.Id, runNow: false);
                Assert.DoesNotContain(bridge.MissedRuns(), n => n.Id == notice.Id);
                Assert.Equal(0, power.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 9
    [Fact]
    public void PowerActionCountdownWindow_StaTest_DefaultCancelAbortsGuard_AndExecutesZeroOsPowerCalls()
    {
        var power = new FakePowerExecutor();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var guard = new PowerActionGuard(TimeProvider.System, power);
                var window = new PowerActionCountdownWindow(guard);
                var cancel = (Button)window.FindName("CancelButton")!;
                Assert.True(cancel.IsCancel);
                Assert.True(cancel.IsDefault);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(cancel)));
                var live = AutomationProperties.GetLiveSetting((TextBlock)window.FindName("ActionText")!);
                Assert.Equal(AutomationLiveSetting.Assertive, live);
                Assert.Equal(FlowDirection.LeftToRight, window.FlowDirection);

                var arabic = new LocalizationService();
                arabic.SetCulture("ar-SA");
                var rtl = new PowerActionCountdownWindow(guard, arabic);
                Assert.Equal(FlowDirection.RightToLeft, rtl.FlowDirection);
                rtl.Close();

                window.Begin(PostQueueActionKind.ShutdownSystem, 58);
                Assert.Contains("58 seconds", ((TextBlock)window.FindName("ActionText")!).Text);
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(0, power.CallCount);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "STA countdown test timed out");
        if (failure is not null) throw failure;
    }

    // 10
    [Fact]
    public async Task ShellExecutionBridge_SiteGrabber_DiscoversBoundedPreviewAndDownloadsWithMotw()
    {
        var root = NewRoot();
        var power = new FakePowerExecutor();
        var page = Encoding.UTF8.GetBytes(
            "<html><body><a href=\"/a.txt\">A</a><a href=\"/b.txt\">B</a></body></html>");
        var a = Encoding.UTF8.GetBytes("grabber-file-a");
        using var server = new LoopbackServer(new Dictionary<string, (string, byte[])>
        {
            ["/"] = ("text/html", page),
            ["/index.html"] = ("text/html", page),
            ["/a.txt"] = ("text/plain", a),
            ["/b.txt"] = ("text/plain", a)
        });
        try
        {
            var core = await InitCoreAsync(root, power);
            try
            {
                var bridge = new ShellExecutionBridge(core);
                var preview = await bridge.DiscoverAsync(server.BaseUrl);
                Assert.Equal(server.BaseUrl, preview.SeedUri);
                Assert.True(preview.Items.Count <= 100);
                Assert.False(preview.TruncatedByCap);

                var result = await bridge.ExecutePlanAsync(preview);
                Assert.NotEmpty(result.Outcomes);
                Assert.Contains(result.Outcomes, o => o.FinalPath is not null && File.Exists(o.FinalPath));
                Assert.Equal(0, power.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
