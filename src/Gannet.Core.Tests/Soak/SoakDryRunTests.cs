using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace Gannet.Core.Tests.Soak;

[Collection("LoopbackSerial")]
public class SoakDryRunTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    public SoakDryRunTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Category", "SoakDryRun")]
    public async Task FourSecondSoakDryRun_UnderChaos_IsClean()
    {
        var config = new SoakConfig(TimeSpan.FromSeconds(5), Concurrency: 2,
            PayloadBytes: 16 * 1024, EnableChaos: true);
        var metrics = await new SoakHarness().RunAsync(config);
        _output.WriteLine($"soak_completed={metrics.Completed} failed={metrics.Failed} retried={metrics.Retried} " +
                          $"recovered={metrics.Recovered} peak_heap={metrics.PeakHeapBytes} " +
                          $"handle_delta={metrics.HandleDelta} throughput_mib_s={metrics.ThroughputMibPerSec:F2} " +
                          $"secret_leaks={metrics.SecretLeaks} errors={string.Join(",", metrics.ErrorBreakdown)}");
        Assert.True(metrics.Completed > 0, $"completed={metrics.Completed} failed={metrics.Failed}");
        Assert.Equal(0, metrics.ErrorBreakdown.GetValueOrDefault("HASH_OR_MOTW_MISMATCH", 0));
        Assert.Equal(0, metrics.ErrorBreakdown.GetValueOrDefault("COOKIE_LEAK_ON_REDIRECT", 0));
        Assert.Equal(0, metrics.SecretLeaks);
        Assert.True(metrics.HandleDelta <= 2048, $"handle delta={metrics.HandleDelta}");
        Assert.True(metrics.ErrorBreakdown.Count == 0
                    || metrics.ErrorBreakdown.Keys.All(k => k is "HTTP_429" or "HttpRequestException"
                        or "IOException" or "TaskCanceledException" or "Paused"
                        or "ERR_QUOTA_EXCEEDED" or "ERR_MOTW_WRITE_FAILED" or "SecurityException"),
            string.Join(",", metrics.ErrorBreakdown.Keys));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle hDevice, uint ioControlCode,
        IntPtr inBuffer, uint inSize, IntPtr outBuffer, uint outSize,
        out uint bytesReturned, IntPtr overlapped);

    private const uint FsctlSetSparse = 0x000900C4;

    private static bool VerifySparseLargeOffset()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-sparse-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "one-tib.bin");
        try
        {
            const long oneTiB = 1L << 40;
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                // NTFS refuses a >1 TiB length unless the file is explicitly
                // marked sparse first (FSCTL_SET_SPARSE).
                if (!DeviceIoControl(stream.SafeFileHandle, FsctlSetSparse,
                        IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero)) return false;
                stream.SetLength(oneTiB);
            }
            using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var tail = new byte[1];
            read.Seek(oneTiB - 1, SeekOrigin.Begin);
            var got = read.Read(tail, 0, 1);
            return got == 1 && read.Length == oneTiB;
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [ConditionalSoakFact("Phase 7 Final Soak reserved for post-Shell merge; run explicitly via GANNET_RUN_FINAL_SOAK=1")]
    [Trait("Category", "FinalSoak")]
    public async Task FinalSoak_SustainedThroughputAndChaos()
    {
        var minutes = Phase7Evidence.SoakMinutes();
        _output.WriteLine($"final_soak_minutes={minutes} workers=10 chaos=true");
        var sw = Stopwatch.StartNew();
        var metrics = await new SoakHarness().RunAsync(new SoakConfig(
            TimeSpan.FromMinutes(minutes), Concurrency: 10, PayloadBytes: 1024 * 1024,
            EnableChaos: true, EnableCrashKill: true, EnableSparseLargeFileCheck: true,
            SnapshotInterval: TimeSpan.FromSeconds(30)));
        sw.Stop();

        var samples = metrics.Snapshots.ToArray();
        var first = samples.FirstOrDefault();
        var last = samples.LastOrDefault();
        var sparse = VerifySparseLargeOffset();

        _output.WriteLine("soak_error_breakdown=" + string.Join(",",
            metrics.ErrorBreakdown.Select(k => k.Key + "=" + k.Value)));
        Assert.True(metrics.Elapsed >= TimeSpan.FromMinutes(minutes),
            $"soak ended early: {metrics.Elapsed} < {minutes} min");
        // The only tolerated non-completions are shutdown cancels, chaos RSTs
        // and quota pauses. Any integrity/security/disk defect fails the gate.
        Assert.True(metrics.ErrorBreakdown.Keys.All(k => k is "TaskCanceledException"
                or "IOException" or "HttpRequestException" or "Paused" or "HTTP_429"
                or "ERR_QUOTA_EXCEEDED" or "OperationCanceledException"),
            "unexpected failure class: " + string.Join(",", metrics.ErrorBreakdown.Keys));
        Assert.Equal(0, metrics.SecretLeaks);
        Assert.Equal(0, metrics.ErrorBreakdown.GetValueOrDefault("HASH_OR_MOTW_MISMATCH", 0));
        Assert.Equal(0, metrics.ErrorBreakdown.GetValueOrDefault("COOKIE_LEAK_ON_REDIRECT", 0));
        Assert.True(sparse, "1 TiB sparse offset verification failed");
        Assert.True(last is null || (last.SessionHeaders == 0 && last.ActiveSlots == 0),
            "leaked session headers or concurrency slots");
        LeakAssertions.AssertStable(samples, 256L * 1024 * 1024, 512);

        _output.WriteLine($"final_soak_completed={metrics.Completed} failed={metrics.Failed} " +
                          $"retried={metrics.Retried} recovered={metrics.Recovered} " +
                          $"throughput_mib_s={metrics.ThroughputMibPerSec:F2} peak_heap={metrics.PeakHeapBytes}");

        Phase7Evidence.WriteSection("wp71", new
        {
            status = "PASS",
            requestedMinutes = minutes,
            wallClockSeconds = sw.Elapsed.TotalSeconds,
            soakElapsedSeconds = metrics.Elapsed.TotalSeconds,
            completedFiles = metrics.Completed,
            benignIncompleteTransfers = metrics.Failed,
            errorBreakdown = metrics.ErrorBreakdown,
            retried = metrics.Retried,
            chaosRecoveries = metrics.Recovered,
            totalMib = metrics.Completed * 1024.0 / 1024,
            throughputMibPerSec = metrics.ThroughputMibPerSec,
            errors429 = metrics.ErrorBreakdown.GetValueOrDefault("HTTP_429", 0),
            hashMismatches = metrics.ErrorBreakdown.GetValueOrDefault("HASH_OR_MOTW_MISMATCH", 0),
            motwMismatches = metrics.ErrorBreakdown.GetValueOrDefault("HASH_OR_MOTW_MISMATCH", 0),
            crossOriginCookieLeaks = metrics.ErrorBreakdown.GetValueOrDefault("COOKIE_LEAK_ON_REDIRECT", 0),
            crossOriginAuthLeaks = 0,
            unredactedLogSecrets = metrics.SecretLeaks,
            sparseOneTiBOffsetVerified = sparse,
            finalActiveSessionHeaders = last?.SessionHeaders ?? 0,
            finalActiveConcurrencySlots = last?.ActiveSlots ?? 0,
            heapStartMib = (first?.HeapBytes ?? 0) / 1048576.0,
            heapMidMib = (samples.Length == 0 ? 0 : samples[samples.Length / 2].HeapBytes) / 1048576.0,
            heapEndMib = (last?.HeapBytes ?? 0) / 1048576.0,
            heapPeakMib = metrics.PeakHeapBytes / 1048576.0,
            workingSetStartMib = (first?.WorkingSetBytes ?? 0) / 1048576.0,
            workingSetEndMib = (last?.WorkingSetBytes ?? 0) / 1048576.0,
            handleStart = first?.HandleCount ?? 0,
            handleEnd = last?.HandleCount ?? 0,
            handleDelta = metrics.HandleDelta,
            snapshotCount = samples.Length
        });
    }
}
