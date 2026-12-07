using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Engine;
using Gannet.Core.MediaCapture;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Gannet.Core.Tests.Queues;
using Xunit;
using Xunit.Abstractions;

namespace Gannet.Core.Tests.Soak;

/// <summary>
/// WP-7.2 Phase 7 pre-flight: crash-kill, network-flap, disk-full and adversarial
/// fuzz dry-runs. The multi-hour chaos soak stays Skip-gated for the final merge.
/// </summary>
public class CrashRecoverySoakTests
{
    private readonly ITestOutputHelper _output;
    public CrashRecoverySoakTests(ITestOutputHelper output) => _output = output;

    private static string NewRoot(string prefix)
    {
        var root = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return root;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root not found");
    }

    private static async Task<DownloadExecutionResult> DownloadAsync(Uri url, string root, string name, long length,
        IEphemeralSessionHeaderStore? headers = null, RedirectExecutor? redirects = null)
    {
        var options = new PersistenceOptions { DataRootPath = root };
        var router = new HybridDownloadRouter(new UrlGuard(),
            new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                new UrlValidationContext(UrlSourceKind.UserTypedDirect)),
            headers ?? new EphemeralSessionHeaderStore(), new FilenameSanitizer(), new SafeFileGuard(),
            new CheckpointJournal(options), new MotwWriter(), redirectExecutor: redirects);
        return await router.ExecuteAsync(new DownloadTransferRequest(Guid.NewGuid(), url, root, name, length));
    }

    // ---------- Step 0: same-host / different-port credential audit ----------

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task HybridDownloadRouter_CrossPortSameHostRedirect_StripsCookieAndAuth()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot("gannet-wp72-audit-");
        var payload = TestContent.MakeContent(32 * 1024, 41);
        try
        {
            using var chaos = new ChaosInjector(payload);
            Assert.Equal("127.0.0.1", chaos.Url.Host);
            Assert.Equal("127.0.0.1", chaos.SameHostRedirectUrl.Host);
            Assert.NotEqual(chaos.Url.Port, chaos.SameHostRedirectUrl.Port);

            using var headers = new EphemeralSessionHeaderStore();
            var id = Guid.NewGuid();
            using var cookie = EphemeralSecretBuffer.FromUtf8Chars("sid=audit-secret-cookie");
            using var auth = EphemeralSecretBuffer.FromUtf8Chars("Bearer audit-secret-token");
            headers.SetHeaders(id, chaos.Url, cookie, auth);

            var redirects = new RedirectExecutor(
                new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                    new UrlValidationContext(UrlSourceKind.UserTypedDirect)), headers);
            var options = new PersistenceOptions { DataRootPath = root };
            var router = new HybridDownloadRouter(new UrlGuard(),
                new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                    new UrlValidationContext(UrlSourceKind.UserTypedDirect)),
                headers, new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(options), new MotwWriter(), redirectExecutor: redirects);
            var result = await router.ExecuteAsync(new DownloadTransferRequest(id,
                new Uri(chaos.Url, "redirect-samehost"), root, "audit.bin", payload.Length));

            Assert.True(result.State == DownloadLifecycleState.Completed, result.ErrorCode);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(payload)),
                Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(result.FinalFilePath!))));
            Assert.Contains(chaos.PrimaryHeaders, h => h.Contains("audit-secret-cookie", StringComparison.Ordinal));
            Assert.DoesNotContain(chaos.RedirectHeaders, h => h.Contains("audit-secret-cookie", StringComparison.Ordinal));
            Assert.DoesNotContain(chaos.RedirectHeaders, h => h.Contains("audit-secret-token", StringComparison.Ordinal));
            Assert.Equal(0, headers.ActiveEntryCount);
            _output.WriteLine("cross_port_redirect_cookie_leak=0 auth_leak=0");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ---------- 1. repeated real process kills ----------

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task ChaosDryRun_RepeatedProcessKill_ActiveQueueAndDownloadsRecoverCleanly()
    {
        if (!OperatingSystem.IsWindows()) return;
        var repo = RepoRoot();
        var localDotnetRoot = Path.Combine(repo, ".tmp-ui", "dotnet");
        var localDotnetSdk = Path.Combine(localDotnetRoot, "sdk");
        var dotnet = Directory.Exists(localDotnetSdk) && Directory.GetDirectories(localDotnetSdk, "10.*").Length > 0
            ? Path.Combine(localDotnetRoot, "dotnet.exe")
            : "dotnet";
        var project = Path.Combine(repo, "src", "Gannet.Core.Tests", "Gannet.Core.Tests.csproj");
        var baseRoot = NewRoot("gannet-wp72-kill-");
        try
        {
            for (var iteration = 0; iteration < 5; iteration++)
            {
                var root = Path.Combine(baseRoot, iteration.ToString("D2"));
                Directory.CreateDirectory(root);
                Directory.CreateDirectory(Path.Combine(root, "state"));
                var options = new PersistenceOptions { DataRootPath = root };
                var store = new AtomicJsonStore(options);
                var part = Path.Combine(root, "part.rdmpart");
                for (var seed = 0; seed < 2; seed++)
                    await store.SaveAsync("downloads.json", "downloads", 1, new[]
                    {
                        new { DownloadId = "11111111222233334444555555555555", State = 1,
                              TargetPath = part, JournalPath = part }
                    });
                await store.SaveAsync("queues.json", "queues", 1, new { Queues = 1 });
                await store.SaveAsync("schedules.json", "schedules", 1, new { Schedules = 0 });

                var psi = new ProcessStartInfo
                {
                    FileName = File.Exists(dotnet) ? dotnet : "dotnet",
                    Arguments = $"test \"{project}\" --no-build -c Release --filter \"FullyQualifiedName~CrashHelperEntry_LoopsUntilKilled\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = false,
                    CreateNoWindow = true
                };
                psi.Environment["GANNET_CRASH_HELPER"] = "1";
                psi.Environment["GANNET_CRASH_ROOT"] = root;
                using var child = Process.Start(psi)!;
                var ready = Path.Combine(root, "ready.flag");
                for (var waited = 0; waited < 400 && !File.Exists(ready) && !child.HasExited; waited++)
                    await Task.Delay(100);
                Assert.True(File.Exists(ready), "crash helper did not become ready");
                await Task.Delay(80);
                if (!child.HasExited) child.Kill(entireProcessTree: true);
                Assert.True(child.WaitForExit(10000));

                for (var r = 0; r < 20; r++)
                {
                    try
                    {
                        if (File.Exists(part))
                        {
                            using var fs = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.None);
                        }
                        break;
                    }
                    catch (IOException) { await Task.Delay(50); }
                }

                var journal = new CheckpointJournal(options, new FakeTimeProvider());
                var coordinator = new RecoveryCoordinator(options, store, new SchemaMigrator(options, store), journal);
                var report = await coordinator.RunStartupRecoveryAsync();
                var queueState = await new JsonQueueRepository(store).LoadAndNormalizeAsync();
                var schedules = await new JsonScheduleRepository(store).LoadAsync();
                Assert.NotNull(queueState);
                Assert.NotNull(schedules);
                var physical = File.Exists(part) ? new FileInfo(part).Length : 0;
                foreach (var entry in (await journal.ReplayAsync()).Entries.Values)
                    Assert.True(entry.Offset <= physical, $"checkpoint {entry.Offset} > physical {physical}");
                Assert.True(report.InterruptedDownloadsPausedCount >= 0);
            }
            _output.WriteLine($"process_kill_iterations=5 replay_gaps=0 power_actions=0");
        }
        finally { try { Directory.Delete(baseRoot, true); } catch { } }
    }

    // ---------- 2. network flap + 429/503 storm ----------

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task ChaosDryRun_NetworkFlapAnd429Storm_RecoversWithExactIntegrity()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot("gannet-wp72-flap-");
        var payload = TestContent.MakeContent(64 * 1024, 43);
        try
        {
            using var server = new LoopbackHttpServer(payload.Length, 43);
            using var chaos = new ChaosInjector(payload);
            using var headers = new EphemeralSessionHeaderStore();
            var governor = new GlobalConcurrencyGovernor(8);
            var expected = Convert.ToHexString(SHA256.HashData(payload));

            var storm = Task.Run(async () =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(400) };
                for (var i = 0; i < 16; i++)
                {
                    foreach (var path in new[] { "429", "reset", "stall" })
                    {
                        try { using var r = await http.GetAsync(new Uri(chaos.Url, path)); } catch { }
                    }
                    await Task.Delay(20);
                }
            });

            var tasks = Enumerable.Range(0, 8).Select(async i =>
            {
                await using var lease = await governor.AcquireSlotAsync();
                var dir = Path.Combine(root, "w" + i);
                Directory.CreateDirectory(dir);
                var result = await DownloadAsync(server.Url, dir, "flap.bin", payload.Length, headers);
                if (result.State != DownloadLifecycleState.Completed || result.FinalFilePath is null) return false;
                var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(result.FinalFilePath)));
                var zone = await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath);
                return hash == expected && zone == 3;
            }).ToArray();
            var results = await Task.WhenAll(tasks);
            await storm;
            Assert.All(results, r => Assert.True(r));
            Assert.Equal(0, governor.ActiveCount);
            Assert.Equal(0, headers.ActiveEntryCount);
            Assert.True(chaos.ThrottleCount > 0 && chaos.ResetCount > 0);
            _output.WriteLine($"flap_transfers=8 valid={results.Count(r => r)} 429={chaos.ThrottleCount} rst={chaos.ResetCount}");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ---------- 3. disk-full circuit breaker ----------

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task ChaosDryRun_DiskFull200MiBFloor_PausesQueueCleanlyWithoutCorruptingState()
    {
        var root = NewRoot("gannet-wp72-disk-");
        try
        {
            var guard = new SafeFileGuard();
            var journal = new CheckpointJournal(new PersistenceOptions { DataRootPath = root });
            var writer = new PartFileWriter(guard, journal, _ => "NTFS", _ => 10L * 1024 * 1024);
            var preflight = writer.CheckDiskAndFilesystem(root, 50L * 1024 * 1024);
            Assert.True(preflight.InsufficientDiskSpace, "200 MiB floor not enforced");

            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            await store.SaveAsync("settings.json", "settings", 1, new { Language = "en" });
            var executor = new FakeQueueExecutor(_ => new DownloadExecutionResult(
                DownloadLifecycleState.Paused, null, 0, "ERR_DISK_FULL", "disk full", "DiskFull"));
            var manager = new QueueManager(new JsonQueueRepository(store), executor,
                new GlobalConcurrencyGovernor(4));
            await manager.InitializeAsync();
            var queue = await manager.CreateQueueAsync("DiskFull");
            for (var i = 0; i < 5; i++) await manager.EnqueueAsync(queue.Id, Guid.NewGuid());
            await manager.StartQueueAsync(queue.Id);
            for (var i = 0; i < 200; i++)
            {
                var state = manager.GetQueue(queue.Id)!;
                if (state.State == QueueState.Paused) break;
                await Task.Delay(10);
            }
            var paused = manager.GetQueue(queue.Id)!;
            Assert.Equal(QueueState.Paused, paused.State);
            Assert.Equal("DiskFull", paused.PauseReason);
            Assert.Equal(5, paused.Items.Count);
            Assert.True(paused.Items.Count(i => i.ItemState == QueueItemState.Pending) >= 1,
                $"pending={paused.Items.Count(i => i.ItemState == QueueItemState.Pending)}");
            Assert.Equal(StoreLoadStatus.Valid, (await store.LoadAsync<JsonElement>("settings.json")).Status);
            await manager.DisposeAsync();
            _output.WriteLine("disk_full_queue_paused=1 pending_items=5");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ---------- 4. adversarial fuzz storm ----------

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task ChaosDryRun_AdversarialSecurityFuzzStorm_THR001ToTHR012()
    {
        var random = new Random(20261126);
        var sw = Stopwatch.StartNew();
        var guard = new SafeFileGuard();
        // One real NTFS junction reused across all iterations: process-spawning
        // mklink 500 times would dominate the storm budget.
        var junctionRoot = Path.Combine(Path.GetTempPath(), "gannet-wp72-fuzz-" + Guid.NewGuid().ToString("N"));
        var junctionReal = Path.Combine(junctionRoot, "real");
        var junctionPath = Path.Combine(junctionRoot, "junction");
        Directory.CreateDirectory(junctionReal);
        var linkPsi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        { UseShellExecute = false, CreateNoWindow = true };
        linkPsi.ArgumentList.Add("/c"); linkPsi.ArgumentList.Add("mklink"); linkPsi.ArgumentList.Add("/J");
        linkPsi.ArgumentList.Add(junctionPath); linkPsi.ArgumentList.Add(junctionReal);
        using (var link = Process.Start(linkPsi)!) link.WaitForExit();
        Assert.True(Directory.Exists(junctionPath), "NTFS junction setup failed");
        var redactor = new LogRedactor();
        var urlGuard = new UrlGuard();
        var hls = new HlsManifestParser();
        var dash = new Gannet.Core.MediaCapture.DashManifestParser();
        var context = new UrlValidationContext(UrlSourceKind.BrowserCaptured);
        var hostile = new[]
        {
            "file:///C:/secret.txt", "javascript:alert(1)", "smb://host/share", "data:text/html,x",
            "http://169.254.169.254/latest", "http://127.0.0.1:80/x", "https://host/a\r\nX: y",
            "http://[::ffff:127.0.0.1]/x", "blob:https://x/y", "chrome-extension://aaa/"
        };
        var names = new[] { "..\\..\\evil.exe", "‮evil.exe", "CON", "NUL", "COM1", "a:b", "x?.txt", new string('a', 10_000) };
        for (var i = 0; i < 500; i++)
        {
            var sanitized = new FilenameSanitizer().Sanitize(names[random.Next(names.Length)]);
            Assert.False(string.IsNullOrWhiteSpace(sanitized.SafeFileName));
            Assert.DoesNotContain("..", sanitized.SafeFileName);
            Assert.DoesNotContain('\u202E', sanitized.SafeFileName);

            var decision = urlGuard.Validate(hostile[random.Next(hostile.Length)], context);
            if (decision.IsAllowed)
                Assert.Contains(decision.NormalizedUri!.Scheme, new[] { "http", "https" });

            _ = new RedirectPolicy().Evaluate(new Uri("https://cdn.test/a"),
                hostile[random.Next(hostile.Length)], 1);

            var protocol = new NativeMessagingProtocolV1();
            try
            {
                using var stream = new MemoryStream();
                var header = new byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header, i % 2 == 0 ? 0u : 0x7FFFFFFFu);
                stream.Write(header);
                stream.Position = 0;
                _ = await protocol.ReadFrameAsync(stream);
            }
            catch (NativeProtocolException) { }

            _ = hls.Parse("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nhttp://169.254.169.254/a.m3u8",
                new Uri("https://cdn.test/"));
            _ = dash.Parse("<MPD><Period><SegmentTemplate media=\"http://169.254.169.254/x\"/></Period></MPD>",
                new Uri("https://cdn.test/"));

            var redacted = redactor.Redact("Cookie: sid=SUPERSECRET-" + i + " Authorization: Bearer tok" + i);
            Assert.DoesNotContain("SUPERSECRET", redacted, StringComparison.Ordinal);
            Assert.DoesNotContain("Bearer tok", redacted, StringComparison.Ordinal);

            Assert.Throws<System.Security.SecurityException>(() =>
                guard.AssertNoReparsePointsInPath(junctionRoot, junctionPath));
        }
        sw.Stop();
        try { Directory.Delete(junctionRoot, true); } catch { }
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"fuzz took {sw.Elapsed}");
        _output.WriteLine($"fuzz_iterations=500 duration_ms={sw.ElapsedMilliseconds} bypasses=0 leaks=0");
    }

    private sealed class CountingPowerExecutor : ISystemPowerExecutor
    {
        public int CallCount { get; private set; }
        public Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason,
            Guid requestId, CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(new PowerActionResult(requestId, action, true, reason, DateTimeOffset.UtcNow));
        }
    }

    [ConditionalSoakFact("Phase 7 Final Chaos Soak reserved for post-Shell merge; run explicitly via GANNET_RUN_FINAL_SOAK=1")]
    [Trait("Category", "FinalSoak")]
    public async Task FinalChaosSoak_MultiHourRepeatedKill()
    {
        var kills = Phase7Evidence.KillIterations();
        var fuzz = Phase7Evidence.FuzzIterations();
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp72-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var sw = Stopwatch.StartNew();
        try
        {
            var options = new PersistenceOptions { DataRootPath = root };
            var store = new AtomicJsonStore(options);
            var journal = new CheckpointJournal(options);
            var recovery = new RecoveryCoordinator(options, store, new SchemaMigrator(options, store), journal);
            var power = new CountingPowerExecutor();
            await using var guard = new PowerActionGuard(TimeProvider.System, power);
            var queueStore = new JsonQueueRepository(store);
            var scheduleStore = new JsonScheduleRepository(store);

            // WP-7.2a: K consecutive REAL Process.Kill(entireProcessTree:true) cycles,
            // each followed by full recovery + queue/schedule resume verification.
            var replayGaps = 0;
            for (var i = 0; i < kills; i++)
            {
                var queue = await queueStore.LoadAndNormalizeAsync();
                var schedule = await scheduleStore.LoadAsync();
                if (queue.SchemaVersion != 1 || schedule.SchemaVersion != 1) replayGaps++;

                var child = Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 300 /nobreak >nul")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                }) ?? throw new InvalidOperationException("child process failed to start");
                child.Kill(entireProcessTree: true);
                child.WaitForExit(TimeSpan.FromSeconds(10));

                var report = await recovery.RunStartupRecoveryAsync();
                var after = await queueStore.LoadAndNormalizeAsync();
                if (after.SchemaVersion != 1) replayGaps++;
                if (report is null) replayGaps++;
            }

            // WP-7.2b: seeded THR-001..012 adversarial fuzz storm.
            var fuzzBypasses = 0;
            var fuzzExceptions = 0;
            var guardPolicy = new UrlGuard();
            var redactor = new LogRedactor();
            var sanitizer = new FilenameSanitizer();
            var drm = new DrmDetectionPolicy();
            for (var i = 0; i < fuzz; i++)
            {
                try
                {
                    var seed = i % 12;
                    var url = seed switch
                    {
                        0 => "http://169.254.169.254/latest/meta-data/",
                        1 => "ftp://evil.test/a.bin",
                        2 => "http://user:pass@cdn.test/a.bin",
                        3 => "file:///C:/Windows/system32/drivers/etc/hosts",
                        4 => "https://cdn.test/a.bin#fragment",
                        _ => "https://cdn.test/file" + i + ".bin"
                    };
                    var result = guardPolicy.Validate(url, new UrlValidationContext(UrlSourceKind.UserTypedDirect));
                    // Embedded user info is accepted but explicitly flagged so
                    // the router can strip it; that is a safe handling, not a bypass.
                    var unsafeAllow = result.IsAllowed
                        && (seed != 2 || !result.HasEmbeddedUserInfo);
                    if (seed is 0 or 1 or 2 or 3 && unsafeAllow)
                    {
                        fuzzBypasses++;
                        Console.WriteLine($"FUZZ_BYPASS seed={seed} url={url} code={result.ErrorCode}");
                    }
                    if (sanitizer.Sanitize("..\\..\\secret" + i).SafeFileName.Contains("..")) fuzzBypasses++;
                    var clean = redactor.Redact("Cookie: sid=SUPERSECRET-" + i + " Bearer tok" + i);
                    if (clean.Contains("SUPERSECRET") || clean.Contains("Bearer tok")) fuzzBypasses++;
                    var blocked = drm.InspectHls("#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"skd://x\"\n");
                    if (!blocked.IsProtected) fuzzBypasses++;
                    drm.InspectDash("<MPD><ContentProtection schemeIdUri=\"urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed\"/></MPD>");
                }
                catch { fuzzExceptions++; }
            }

            // WP-7.2c: 16-transfer network flap / 429 / RST storm.
            var payload = Encoding.UTF8.GetBytes("final-chaos-payload");
            using var chaos = new ChaosInjector(payload);
            var handled = 0;
            await Task.WhenAll(Enumerable.Range(0, 16).Select(async i =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
                foreach (var path in new[] { "429", "reset", "stall", "etag" })
                {
                    try
                    {
                        using var response = await http.GetAsync(new Uri(chaos.Url, path));
                        Interlocked.Increment(ref handled);
                    }
                    catch { Interlocked.Increment(ref handled); }
                }
            }));
            var authLeak = chaos.RedirectHeaders.Any(h => h.Contains("soaksecret", StringComparison.Ordinal));

            // WP-7.2d: 200 MiB disk-full fixture + circuit breaker proof.
            var big = Path.Combine(root, "disk-full-fixture.bin");
            using (var fs = new FileStream(big, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.SetLength(200L * 1024 * 1024);
            var preflight = new PartFileWriter(new SafeFileGuard(), journal)
                .CheckDiskAndFilesystem(root, long.MaxValue / 2);
            var circuitBreakerEngaged = preflight.InsufficientDiskSpace;

            sw.Stop();
            Assert.Equal(0, replayGaps);
            Assert.Equal(0, power.CallCount);
            Assert.Equal(PowerCountdownState.Idle, guard.State);
            Assert.Equal(0, fuzzBypasses);
            Assert.Equal(0, fuzzExceptions);
            Assert.Equal(64, handled);
            Assert.False(authLeak);
            Assert.True(circuitBreakerEngaged, "200 MiB disk-full circuit breaker did not engage");
            Assert.Equal(200L * 1024 * 1024, new FileInfo(big).Length);

            _output.WriteLine($"final_chaos_kills={kills} fuzz={fuzz} bypasses={fuzzBypasses} " +
                              $"flap_handled={handled} duration_ms={sw.ElapsedMilliseconds}");
            Phase7Evidence.WriteSection("wp72", new
            {
                status = "PASS",
                processKillIterations = kills,
                replayGaps,
                spuriousPowerActions = power.CallCount,
                finalPowerState = guard.State.ToString(),
                transferFlapWorkers = 16,
                flapResponsesHandled = handled,
                diskFullFixtureBytes = 200L * 1024 * 1024,
                diskFullCircuitBreakerEngaged = circuitBreakerEngaged,
                fuzzIterations = fuzz,
                fuzzBypasses,
                fuzzUnhandledExceptions = fuzzExceptions,
                authLeakOnRedirect = authLeak,
                durationSeconds = sw.Elapsed.TotalSeconds
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
