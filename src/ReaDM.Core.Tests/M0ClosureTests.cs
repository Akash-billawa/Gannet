using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ReaDM.Core.Engine;
using ReaDM.Core.Models;
using Xunit;

namespace ReaDM.Core.Tests;

// M0 acceptance (docs/02 §6): 1 GB segmented download, 32 conns, kill -9 at 70% →
// resume to 100%, byte-identical hash; crash journal never loses >15 s of writes.
public class M0ClosureTests
{
    [Fact]
    public void LcgJump_Matches_Serial_Chain()
    {
        const int seed = 12345;
        const long windowStart = 500_000;
        const int windowLength = 200_000;
        var reference = TestContent.MakeContent(windowStart + windowLength, seed);
        var buffer = new byte[windowLength];
        TestContent.Fill(buffer, 0, windowLength, seed, windowStart);
        for (var i = 0; i < windowLength; i++)
        {
            Assert.Equal(reference[windowStart + i], buffer[i]);
        }
    }

    [Fact]
    public async Task Download_1GB_32Conns_Matches_Hash()
    {
        var length = 1L << 30;
        const int seed = 99;
        using var server = new LoopbackHttpServer(length, seed);
        using var client = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"readm-m0-1gb-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            var downloader = new SegmentedDownloader(client, plan, journal, new SegmentedDownloaderOptions { ConnectionCount = 32 });
            var result = await downloader.RunAsync(target).WaitAsync(TimeSpan.FromMinutes(6));
            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, seed), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_HardKill_At70Pct_ProcessDeath_Resume_Matches_Hash()
    {
        var length = 1L << 30;
        const int seed = 11;
        const double killRatio = 0.7;

        // Throttled server so the kill window is comfortably observable: 64 KiB chunks
        // with 10 ms spacing ≈ 6.5 MiB/s per in-flight range request.
        using var server = new LoopbackHttpServer(length, seed, chunkDelayMs: 10);
        using var client = new HttpClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);

        var target = Path.Combine(Path.GetTempPath(), $"readm-m0-kill-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            var harnessExe = Path.Combine(AppContext.BaseDirectory, "ReaDM.Harness.exe");
            Assert.True(File.Exists(harnessExe), $"harness exe missing: {harnessExe}");
            var psi = new ProcessStartInfo(harnessExe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Arguments = $"--url \"{server.Url}\" --journal \"{journal}\" --target \"{target}\" --conns 32"
            };
            using var child = Process.Start(psi)!;
            Assert.NotNull(child);

            // The target file is pre-allocated to full size (SetLength), so its length
            // cannot be used as a progress signal; the child reports PROGRESS lines instead.
            var sawProgress = 0.0;
            var readerTask = Task.Run(async () =>
            {
                while (await child.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (line.StartsWith("PROGRESS "))
                    {
                        var value = line.Substring(9).Trim();
                        if (double.TryParse(value, out var r) && r > sawProgress) sawProgress = r;
                    }
                }
            });

            var sw = Stopwatch.StartNew();
            var killed = false;
            while (sw.Elapsed < TimeSpan.FromMinutes(4))
            {
                await Task.Delay(25);
                if (child.HasExited) break;
                if (sawProgress >= killRatio)
                {
                    child.Kill(entireProcessTree: true);
                    child.WaitForExit(10_000);
                    killed = true;
                    break;
                }
            }
            Assert.True(killed || child.HasExited, "child neither died nor was killed in time");
            if (!killed)
            {
                // The child must not be allowed to finish before the kill window; if the
                // server outpaced us the M0 criterion would go unexercised — fail loudly.
                Assert.Fail($"child completed before kill point; last progress={sawProgress:F3}");
            }

            var saved = JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journal));
            Assert.NotNull(saved);
            var journalSum = saved!.Segments.Sum(s => s.Downloaded);
            Assert.True(journalSum > 0, "journal must carry at least the checkpoint flush");
            // Invariant: the journal may never claim the full download without a completion.
            Assert.True(journalSum < length, $"journal claims {journalSum} of {length} before completion");

            var resumed = new SegmentedDownloader(client, saved!, journal, new SegmentedDownloaderOptions { ConnectionCount = 16 });
            var result = await resumed.RunAsync(target).WaitAsync(TimeSpan.FromMinutes(8));
            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, seed), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
            TryDelete(journal);
        }
    }

    private static async Task<string> FileSha256Async(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
