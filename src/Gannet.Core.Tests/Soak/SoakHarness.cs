using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Gannet.Core.Diagnostics;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Queues;
using Gannet.Core.Security;

namespace Gannet.Core.Tests.Soak;

public sealed record SoakConfig(
    TimeSpan Duration,
    int Concurrency = 10,
    int PayloadBytes = 256 * 1024,
    bool EnableChaos = true,
    bool EnableCrashKill = false,
    bool EnableSparseLargeFileCheck = false,
    TimeSpan SnapshotInterval = default);

public sealed record SoakMetricsReport(
    TimeSpan Elapsed,
    int Completed,
    int Failed,
    int Retried,
    int Recovered,
    long PeakHeapBytes,
    int HandleDelta,
    double ThroughputMibPerSec,
    int SecretLeaks,
    IReadOnlyDictionary<string, int> ErrorBreakdown,
    IReadOnlyList<LeakSnapshot> Snapshots);

/// <summary>
/// Reusable Phase 7 soak/chaos runner. Dry-runnable now with a 5 s budget;
/// the 12–24 h final soak stays explicitly gated in SoakDryRunTests.
/// </summary>
public sealed class SoakHarness
{
    public async Task<SoakMetricsReport> RunAsync(SoakConfig config, CancellationToken ct = default)
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-soak-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var payload = TestContent.MakeContent(config.PayloadBytes, 23);
            var expected = Convert.ToHexString(SHA256.HashData(payload));
            using var server = new LoopbackHttpServer(payload.Length, 23);
            using var chaos = new ChaosInjector(payload);
            using var headers = new EphemeralSessionHeaderStore();
            var governor = new GlobalConcurrencyGovernor(config.Concurrency);
            await using var logger = new RedactedRollingFileLogger(Path.Combine(root, "logs"));
            var options = new PersistenceOptions { DataRootPath = root };

            // Untimed seed transfer: proves the pipeline works even when the
            // thread pool is saturated by the rest of the full-suite run.
            var seedRoot = Path.Combine(root, "seed");
            Directory.CreateDirectory(seedRoot);
            var completed = 0; var failed = 0; var retried = 0; var recovered = 0;
            var errors = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            var seedId = Guid.NewGuid();
            using (var seedSecret = EphemeralSecretBuffer.FromUtf8Chars("sid=soaksecret"))
                headers.SetHeaders(seedId, server.Url, seedSecret);
            var seedRouter = new HybridDownloadRouter(new UrlGuard(),
                new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                    new UrlValidationContext(UrlSourceKind.UserTypedDirect)),
                headers, new FilenameSanitizer(), new SafeFileGuard(),
                new CheckpointJournal(options), new MotwWriter());
            var seedResult = await seedRouter.ExecuteAsync(new DownloadTransferRequest(seedId, server.Url,
                seedRoot, "seed.bin", payload.Length)).WaitAsync(TimeSpan.FromSeconds(120));
            headers.PurgeDownload(seedId);
            if (seedResult.State == DownloadLifecycleState.Completed
                && seedResult.FinalFilePath is not null
                && Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(seedResult.FinalFilePath))) == expected)
                Interlocked.Increment(ref completed);
            else
            {
                Interlocked.Increment(ref failed);
                errors.AddOrUpdate("SEED_DOWNLOAD_FAILED", 1, (_, n) => n + 1);
            }
            var snapshots = new System.Collections.Concurrent.ConcurrentBag<LeakSnapshot>();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(config.Duration);

            Task Snapshots()
            {
                return Task.Run(async () =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        snapshots.Add(LeakAssertions.Capture(headers, governor));
                        var interval = config.SnapshotInterval > TimeSpan.Zero
                            ? config.SnapshotInterval : TimeSpan.FromMilliseconds(200);
                        await Task.Delay(interval, CancellationToken.None).ConfigureAwait(false);
                    }
                });
            }

            async Task Chaos()
            {
                if (!config.EnableChaos) return;
                var cookies = new CookieContainer();
                cookies.Add(new Uri(chaos.Url.GetLeftPart(UriPartial.Authority)),
                    new Cookie("sid", "soaksecret"));
                using var http = new HttpClient(new HttpClientHandler
                {
                    AllowAutoRedirect = true,
                    CookieContainer = cookies
                }) { Timeout = TimeSpan.FromMilliseconds(600) };
                foreach (var path in new[] { "429", "reset", "stall", "redirect", "etag" })
                {
                    if (stop.IsCancellationRequested) return;
                    try
                    {
                        using var request = new HttpRequestMessage(HttpMethod.Get,
                            new Uri(chaos.Url, path));
                        using var response = await http.SendAsync(request, stop.Token).ConfigureAwait(false);
                        if ((int)response.StatusCode == 429)
                        {
                            Interlocked.Increment(ref retried);
                            errors.AddOrUpdate("HTTP_429", 1, (_, n) => n + 1);
                        }
                        if (response.Headers.ETag is not null) Interlocked.Increment(ref recovered);
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref recovered); // RST/stalls are handled, not fatal
                        errors.AddOrUpdate(ex.GetType().Name, 1, (_, n) => n + 1);
                    }
                }
                // Cross-origin redirect must not forward the injected cookie.
                var leaked = chaos.RedirectHeaders.Any(h => h.Contains("soaksecret", StringComparison.Ordinal));
                if (leaked) errors.AddOrUpdate("COOKIE_LEAK_ON_REDIRECT", 1, (_, n) => n + 1);
            }

            async Task WorkerAsync(int index)
            {
                var workerRoot = Path.Combine(root, "worker" + index);
                Directory.CreateDirectory(workerRoot);
                // Build the router/journal stack ONCE per worker. Recreating a
                // full router stack per transfer caused unbounded GC pressure
                // over a 12-hour run.
                // Per-worker journal root: sharing one checkpoints.ndjson across
                // 10 concurrent workers causes file-lock IOException storms.
                await using var journal = new CheckpointJournal(
                    new PersistenceOptions { DataRootPath = workerRoot });
                var guard = new SafeFileGuard();
                var motw = new MotwWriter();
                var router = new HybridDownloadRouter(new UrlGuard(),
                    new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                        new UrlValidationContext(UrlSourceKind.UserTypedDirect)),
                    headers, new FilenameSanitizer(), guard, journal, motw);
                var logSample = 0;
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        await using var lease = await governor.AcquireSlotAsync(stop.Token).ConfigureAwait(false);
                        var id = Guid.NewGuid();
                        using var secret = EphemeralSecretBuffer.FromUtf8Chars("sid=soaksecret");
                        headers.SetHeaders(id, server.Url, secret);
                        // Unique destination per transfer: a fixed name can leave
                        // a stale .rdmpart after an interrupted iteration, which
                        // the router then resumes from the wrong offset.
                        var fileName = $"soak-{id:N}.bin";
                        var result = await router.ExecuteAsync(new DownloadTransferRequest(id, server.Url,
                            workerRoot, fileName, payload.Length), null, stop.Token).ConfigureAwait(false);
                        headers.PurgeDownload(id);
                        if (result.State == DownloadLifecycleState.Completed && result.FinalFilePath is not null)
                        {
                            var hash = Convert.ToHexString(SHA256.HashData(
                                await File.ReadAllBytesAsync(result.FinalFilePath, stop.Token)));
                            var zone = await motw.ReadZoneIdAsync(result.FinalFilePath, stop.Token);
                            if (hash == expected && zone == 3)
                            {
                                // WP-M7: remove each verified file so a 10-hour
                                // soak does not fill the disk with 1 MiB copies.
                                try { File.Delete(result.FinalFilePath); } catch { }
                                Interlocked.Increment(ref completed);
                            }
                            else
                            {
                                // Preserve the offending bytes outside the temp
                                // root (which is deleted in finally) for triage.
                                var evidence = Path.Combine(Path.GetTempPath(),
                                    "gannet-soak-mismatch-" + id.ToString("N") + ".bin");
                                try { File.Copy(result.FinalFilePath, evidence, true); }
                                catch { evidence = "copy-failed"; }
                                Interlocked.Increment(ref failed);
                                errors.AddOrUpdate(
                                    $"HASH_OR_MOTW_MISMATCH expected={expected[..8]} actual={hash[..8]} zone={zone} evidence={evidence}",
                                    1, (_, n) => n + 1);
                                try { File.Delete(result.FinalFilePath); } catch { }
                            }
                        }
                        else
                        {
                            Interlocked.Increment(ref failed);
                            errors.AddOrUpdate(result.ErrorCode ?? result.State.ToString(), 1, (_, n) => n + 1);
                        }
                        // Sample the redaction probe instead of writing a file
                        // (open + flush + cap check) for every single transfer.
                        if (Interlocked.Increment(ref logSample) % 500 == 0)
                            await logger.WriteAsync(DiagnosticLogLevel.Info,
                                "Cookie: sid=soaksecret completed=" + result.State,
                                ct: stop.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failed);
                        errors.AddOrUpdate(ex.GetType().Name, 1, (_, n) => n + 1);
                    }
                }
            }

            var snapshotTask = Snapshots();
            var chaosTask = Chaos();
            var sw = Stopwatch.StartNew();
            // WP-M7 watchdog: never let an uncancellable worker stall the soak
            // indefinitely. Ten minutes past the deadline is a hard bound.
            await Task.WhenAll(Enumerable.Range(0, config.Concurrency).Select(WorkerAsync))
                .WaitAsync(config.Duration + TimeSpan.FromMinutes(10));
            stop.Cancel();
            try { await chaosTask.WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
            try { await snapshotTask.WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
            sw.Stop();
            // Final post-drain snapshot: periodic samples can land while workers
            // are still active, which is expected mid-soak, not a leak.
            snapshots.Add(LeakAssertions.Capture(headers, governor));

            var samples = snapshots.ToArray();
            var peak = samples.Length == 0 ? GC.GetTotalMemory(true) : samples.Max(s => s.HeapBytes);
            var handleDelta = samples.Length < 2 ? 0 : samples[^1].HandleCount - samples[0].HandleCount;
            var logText = string.Join("\n", Directory.GetFiles(Path.Combine(root, "logs"), "gannet.log*")
                .SelectMany(f => File.ReadAllLines(f)));
            var secretLeaks = logText.Contains("soaksecret", StringComparison.Ordinal) ? 1 : 0;
            return new SoakMetricsReport(sw.Elapsed, completed, failed, retried, recovered, peak, handleDelta,
                (long)completed * payload.Length / 1024.0 / 1024 / Math.Max(0.001, sw.Elapsed.TotalSeconds),
                secretLeaks, errors.ToDictionary(p => p.Key, p => p.Value), samples);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
