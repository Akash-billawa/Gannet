using System.Security.Cryptography;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;
using Xunit.Abstractions;

namespace Gannet.Core.Tests;

/// <summary>
/// Permanent regression coverage for the WP-M7 stale .rdmpart resume defect.
/// Invalid partial state must be discarded and re-downloaded, never finalized.
/// </summary>
public class StalePartResumeReproTests
{
    private const int PayloadBytes = 1024 * 1024;
    private readonly ITestOutputHelper _output;
    public StalePartResumeReproTests(ITestOutputHelper output) => _output = output;

    private static readonly string DetailFile = Path.Combine(Path.GetTempPath(), "gannet-repro-details.txt");
    private static readonly object DetailGate = new();
    private static void Detail(string line)
    {
        lock (DetailGate) File.AppendAllText(DetailFile, line + Environment.NewLine);
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-regression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static byte[] WrongBytes(int seed) => TestContent.MakeContent(PayloadBytes, seed);

    private static async Task<(Guid Id, DownloadExecutionResult Result, string? Path, string Hash, int? Zone, long Length)>
        RunAsync(string root, Uri url, byte[] payload, string fileName, string destinationRoot,
            ICheckpointJournal? journal = null, Guid? downloadId = null)
    {
        var id = downloadId ?? Guid.NewGuid();
        if (journal is null)
        {
            await using var owned = new CheckpointJournal(new PersistenceOptions { DataRootPath = destinationRoot });
            return await RunCoreAsync(owned, url, payload, fileName, destinationRoot, id);
        }
        return await RunCoreAsync(journal, url, payload, fileName, destinationRoot, id);
    }

    private static async Task<(Guid Id, DownloadExecutionResult Result, string? Path, string Hash, int? Zone, long Length)>
        RunCoreAsync(ICheckpointJournal activeJournal, Uri url, byte[] payload, string fileName,
            string destinationRoot, Guid id)
    {
        using var headers = new EphemeralSessionHeaderStore();
        var router = new HybridDownloadRouter(
            new UrlGuard(),
            new RedirectPolicy(new UrlGuard(), ResourceLimitsPolicy.Default,
                new UrlValidationContext(UrlSourceKind.UserTypedDirect)),
            headers, new FilenameSanitizer(), new SafeFileGuard(), activeJournal, new MotwWriter());
        var result = await router.ExecuteAsync(
            new DownloadTransferRequest(id, url, destinationRoot, fileName, payload.Length));
        var path = result.FinalFilePath;
        var hash = path is not null && File.Exists(path) ? Sha256(await File.ReadAllBytesAsync(path)) : "n/a";
        var zone = path is not null && File.Exists(path) ? await new MotwWriter().ReadZoneIdAsync(path) : null;
        var length = path is not null && File.Exists(path) ? new FileInfo(path).Length : 0;
        return (id, result, path, hash, zone, length);
    }

    private static void Report(string worker, Guid id, long preexistingLength, string expected,
        (Guid Id, DownloadExecutionResult Result, string? Path, string Hash, int? Zone, long Length) r)
        => Detail($"worker={worker} transfer={id:N} expected={expected} actual={r.Hash} " +
                  $"size={r.Length} zone={r.Zone} state={r.Result.State} " +
                  $"preexistingPartBytes={preexistingLength} final={r.Path}");

    private static void AssertClean(string worker, Guid id, string expected,
        (Guid Id, DownloadExecutionResult Result, string? Path, string Hash, int? Zone, long Length) r,
        long preexistingLength)
    {
        Report(worker, id, preexistingLength, expected, r);
        Assert.Equal(DownloadLifecycleState.Completed, r.Result.State);
        Assert.Equal(expected, r.Hash);
        Assert.Equal(PayloadBytes, r.Length);
        Assert.Equal(3, r.Zone);
    }

    // A
    [Fact]
    public async Task StaleFullLengthWrongBytes_IsRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "A");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            await File.WriteAllBytesAsync(part, WrongBytes(24));
            var r = await RunAsync(root, server.Url, payload, "file.bin", dest);
            AssertClean("A-stale-full", r.Id, expected, r, PayloadBytes);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // B
    [Fact]
    public async Task SparseFullLength_IsRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "B");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            using (var fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.SetLength(PayloadBytes);
            var r = await RunAsync(root, server.Url, payload, "file.bin", dest);
            AssertClean("B-sparse", r.Id, expected, r, PayloadBytes);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // C
    [Fact]
    public async Task FailedCleanupStalePart_IsRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "C");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            await File.WriteAllBytesAsync(part, WrongBytes(99));
            var r = await RunAsync(root, server.Url, payload, "file.bin", dest);
            AssertClean("C-cleanup-fail", r.Id, expected, r, PayloadBytes);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // D
    [Fact]
    public async Task CancelledMidwayWithoutCheckpoint_IsRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "D");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            await File.WriteAllBytesAsync(part, payload.AsMemory(0, PayloadBytes / 2).ToArray());
            var r = await RunAsync(root, server.Url, payload, "file.bin", dest);
            AssertClean("D-cancel-no-journal", r.Id, expected, r, PayloadBytes / 2);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // E
    [Fact]
    public async Task StaleCheckpointWithEtagRotation_IsRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "E");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            var half = payload.AsMemory(0, PayloadBytes / 2).ToArray();
            await File.WriteAllBytesAsync(part, half);
            var options = new PersistenceOptions { DataRootPath = dest };
            await using var journal = new CheckpointJournal(options);
            var downloadId = Guid.NewGuid();
            await journal.RecordPostWriteAsync(downloadId, 0, half.Length,
                "W/\"stale-etag\"", Sha256(half), forceFlush: true);

            var r = await RunAsync(root, server.Url, payload, "file.bin", dest, journal, downloadId);
            AssertClean("E-etag-rotation", r.Id, expected, r, half.Length);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // F
    [Fact]
    public async Task ValidCheckpointWithCorrectBytes_ResumesAndKeepsExactHash()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "F");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            var half = payload.AsMemory(0, PayloadBytes / 2).ToArray();
            await File.WriteAllBytesAsync(part, half);
            var options = new PersistenceOptions { DataRootPath = dest };
            await using var journal = new CheckpointJournal(options);
            var downloadId = Guid.NewGuid();
            await journal.RecordPostWriteAsync(downloadId, 0, half.Length,
                server.ETag, Sha256(half), forceFlush: true);

            var replay = await journal.ReplayAsync();
            var e = replay.Entries[(downloadId, 0)];
            using var probeClient = new HttpClient();
            using var head = await probeClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, server.Url));
            Detail($"F-journal entryEtag={e.EntityTag} probeEtag={head.Headers.ETag?.Tag} " +
                   $"serverEtag={server.ETag} hash={e.ContentHash} offset={e.Offset}");
            var r = await RunAsync(root, server.Url, payload, "file.bin", dest, journal, downloadId);
            AssertClean("F-valid-resume", r.Id, expected, r, half.Length);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // G — concurrency
    [Fact]
    public async Task TenWorkersWithStaleParts_AllRejectedAndRedownloaded()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async worker =>
            {
                var dest = Path.Combine(root, "worker" + worker);
                Directory.CreateDirectory(dest);
                var part = Path.Combine(dest, "file.bin.rdmpart");
                await File.WriteAllBytesAsync(part, WrongBytes(100 + worker));
                var r = await RunAsync(root, server.Url, payload, "file.bin", dest);
                Report("G-worker" + worker, r.Id, PayloadBytes, expected, r);
                return r;
            }));
            Assert.Equal(10, results.Length);
            foreach (var r in results) AssertClean("G-concurrent", r.Id, expected, r, PayloadBytes);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // Durable reset must invalidate an otherwise valid checkpoint
    [Fact]
    public async Task DurableCheckpointReset_ForcesFullRestart()
    {
        var root = NewRoot();
        var payload = TestContent.MakeContent(PayloadBytes, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(payload.Length, 23);
        try
        {
            var dest = Path.Combine(root, "H");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            var half = payload.AsMemory(0, PayloadBytes / 2).ToArray();
            await File.WriteAllBytesAsync(part, half);
            var options = new PersistenceOptions { DataRootPath = dest };
            await using var journal = new CheckpointJournal(options);
            var downloadId = Guid.NewGuid();
            await journal.RecordPostWriteAsync(downloadId, 0, half.Length,
                server.ETag, Sha256(half), forceFlush: true);
            await journal.RecordSegmentResetAsync(downloadId, 0);

            var r = await RunAsync(root, server.Url, payload, "file.bin", dest, journal, downloadId);
            AssertClean("H-durable-reset", r.Id, expected, r, half.Length);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // Segmented valid resume (above the 2 MiB threshold) must send a Range request
    [Fact]
    public async Task SegmentedValidCheckpoint_ResumesFromVerifiedOffsetWithRange()
    {
        const int size = 3 * 1024 * 1024;
        var root = NewRoot();
        var payload = TestContent.MakeContent(size, 23);
        var expected = Sha256(payload);
        using var server = new LoopbackHttpServer(size, 23);
        try
        {
            var dest = Path.Combine(root, "I");
            Directory.CreateDirectory(dest);
            var part = Path.Combine(dest, "file.bin.rdmpart");
            var half = payload.AsMemory(0, size / 2).ToArray();
            await File.WriteAllBytesAsync(part, half);
            var options = new PersistenceOptions { DataRootPath = dest };
            await using var journal = new CheckpointJournal(options);
            var downloadId = Guid.NewGuid();
            await journal.RecordPostWriteAsync(downloadId, 0, half.Length,
                server.ETag, Sha256(half), forceFlush: true);

            var r = await RunAsync(root, server.Url, payload, "file.bin", dest, journal, downloadId);
            var resumed = server.ReceivedHeaders.Any(h => h["Range"]?.Contains("bytes=1572864") == true);
            Detail($"worker=I-segmented-resume transfer={r.Id:N} expected={expected} actual={r.Hash} " +
                   $"size={r.Length} zone={r.Zone} state={r.Result.State} resumeRangeSeen={resumed}");
            Assert.Equal(DownloadLifecycleState.Completed, r.Result.State);
            Assert.Equal(expected, r.Hash);
            Assert.Equal(size, r.Length);
            Assert.Equal(3, r.Zone);
            Assert.True(resumed, "segmented valid resume should send a Range request");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
