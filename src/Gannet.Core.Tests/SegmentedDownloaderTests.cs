using System.Security.Cryptography;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public class SegmentedDownloaderTests
{
    private static HttpClient NewClient() => new();

    [Fact]
    public async Task Download_Completes_And_Matches_Hash()
    {
        var length = 8L << 20;
        using var server = new LoopbackHttpServer(length, seed: 7);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var journal = Path.ChangeExtension(target, ".json");
            var downloader = new SegmentedDownloader(client, plan, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var result = await downloader.RunAsync(target);
            Assert.True(result.Completed);

            var expectedHash = TestContent.Sha256Of(length, 7);
            var actualHash = await FileSha256Async(target);
            Assert.Equal(expectedHash, actualHash);
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Download_Resume_After_Cancel_Matches_Hash()
    {
        var length = 16L << 20;
        using var server = new LoopbackHttpServer(length, seed: 11);
        var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            using var cts = new CancellationTokenSource();
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = new SegmentedDownloader(client, plan, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            first.Progress += p =>
            {
                if (p.Ratio >= 0.7 && !cts.IsCancellationRequested)
                {
                    reached.TrySetResult();
                    cts.Cancel();
                }
            };
            var firstRun = first.RunAsync(target, cts.Token);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
            var r1 = await firstRun.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(r1.Cancelled);
            Assert.False(first.TotalDownloaded >= length);

            var saved = JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journal));
            Assert.NotNull(saved);
            Assert.True(saved.Segments.Sum(s => s.Downloaded) > 0, "journal must carry progress");

            var resumed = new SegmentedDownloader(client, saved!, journal, new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var r2 = await resumed.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(r2.Completed);

            var expectedHash = TestContent.Sha256Of(length, 11);
            var actualHash = await FileSha256Async(target);
            Assert.Equal(expectedHash, actualHash);
        }
        finally
        {
            client.Dispose();
            TryDelete(target);
            TryDelete(journal);
        }
    }

    [Fact]
    public async Task Download_ServerWithoutRanges_UsesSingleSegment()
    {
        var length = 1L << 20;
        using var server = new LoopbackHttpServer(length, seed: 3, supportRange: false);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.False(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var downloader = new SegmentedDownloader(client, plan, Path.ChangeExtension(target, ".json"));
            var result = await downloader.RunAsync(target);
            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 3), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Probe_Reads_ContentDisposition_FileName()
    {
        using var server = new LoopbackHttpServer(1L << 20, seed: 5,
            contentDisposition: "attachment; filename=\"drive-name.zip\"");
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal("drive-name.zip", plan.FileName);
    }

    [Fact]
    public async Task Probe_Sanitizes_ContentDisposition_Path()
    {
        using var server = new LoopbackHttpServer(1L << 20, seed: 6,
            contentDisposition: "attachment; filename=\"..\\nested\\drive-name.zip\"");
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal("drive-name.zip", plan.FileName);
    }

    [Fact]
    public async Task Probe_With_Clen_Param_Succeeds_When_Head_Fails()
    {
        using var client = NewClient();
        // Bogus non-existent host or 404 URL that has clen in query or path
        var testUrl = new Uri("https://127.0.0.1:65530/videoplayback?itag=137&clen=45234120");
        var plan = await SegmentedDownloader.ProbeAsync(client, testUrl);
        Assert.Equal(45234120L, plan.TotalSize);
        Assert.True(plan.AcceptRanges);
        Assert.NotEmpty(plan.Segments);

        var pathUrl = new Uri("https://127.0.0.1:65530/videoplayback/itag/137/clen/98765432/");
        var pathPlan = await SegmentedDownloader.ProbeAsync(client, pathUrl);
        Assert.Equal(98765432L, pathPlan.TotalSize);
        Assert.True(pathPlan.AcceptRanges);
    }

    [Fact]
    public async Task Download_WithHttp2Preference_FallsBackToHttp11()
    {
        var length = 4L << 20;
        using var server = new LoopbackHttpServer(length, seed: 41);
        using var client = HttpProtocol.Configure(new HttpClient());
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);
        Assert.Equal(length, plan.TotalSize);
        Assert.True(plan.AcceptRanges);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        try
        {
            var journal = Path.ChangeExtension(target, ".json");
            var downloader = new SegmentedDownloader(client, plan, journal,
                new SegmentedDownloaderOptions { ConnectionCount = 4 });

            var result = await downloader.RunAsync(target);

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 41), await FileSha256Async(target));
        }
        finally
        {
            TryDelete(target);
        }
    }

    [Fact]
    public async Task Download_Waits_Out_A_Transient_Target_Lock()
    {
        var length = 2L << 20;
        using var server = new LoopbackHttpServer(length, seed: 17);
        using var client = NewClient();
        var plan = await SegmentedDownloader.ProbeAsync(client, server.Url);

        var target = Path.Combine(Path.GetTempPath(), $"gannet-m0-{Guid.NewGuid():N}.bin");
        var journal = Path.ChangeExtension(target, ".json");
        try
        {
            // An external holder (scanner, indexer, VM player) that lets go after
            // a moment: every write open fails with a sharing violation until the
            // foreign handle closes.
            var holder = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
            var release = Task.Run(async () =>
            {
                await Task.Delay(300);
                holder.Dispose();
            });

            var downloader = new SegmentedDownloader(client, plan, journal,
                new SegmentedDownloaderOptions { ConnectionCount = 4 });
            var result = await downloader.RunAsync(target).WaitAsync(TimeSpan.FromSeconds(60));
            await release;

            Assert.True(result.Completed);
            Assert.Equal(TestContent.Sha256Of(length, 17), await FileSha256Async(target));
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
